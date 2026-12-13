"""M0-B. Build Release first. Run python ablation.py check, live or report."""
import datetime, hashlib, json, os, re, subprocess, sys, urllib.request
from pathlib import Path


def check(ok, label):
    if not ok:
        raise ValueError(label)


def sha(data):
    return hashlib.sha256(data).hexdigest().upper()


def dump(obj):
    text = json.dumps(obj, separators=(',', ':'))
    text = re.sub(r'\\u[0-9a-f]{4}', lambda m: '\\u' + m[0][2:].upper(), text)
    for c in "+<>&'":
        text = text.replace(c, '\\u%04X' % ord(c))
    return text


def read(name):
    return json.loads(Path(name).read_bytes())


base = 'M0B_BASELINE_CURRENT.json'
manifest = read(base)
check(manifest['baseline_id'] == 'SOL_V1_PRIMARY_BASELINE', base)
for name, digest in {**manifest['artifact_hashes']['SHA256'],
                     base: 'F9AD9E590047187E5BC95327712B5FACC418E83969D744785ED288F5A46E42EB',
                     'V2.sol.jsonl': '3905E968E8ED709FFCC4D2207E62E6AF73FEBD3FD261C5D682FB34F92034DE72',
                     'V2.boundaries.txt': '6A1AE4A5D25205B195C2DDF38BDECCE3DC3647E7EFD8A1DC57993C50F8462994'}.items():
    check(sha(Path(name).read_bytes()) == digest, name)
for version in ['sol', 'sol-v2']:
    subprocess.run(['dotnet', 'bin/Release/net10.0/M0A.dll', 'report', version],
                   check=True, stdout=subprocess.DEVNULL)
v = read('V1.sol.lock.json')
full = read('V2.sol.lock.json')
model = 'gpt-6.1-sol'
check(v['Config'] == full['Config'] and v['Config']['model'] == model, 'model')
boundary = full['boundary']
check(Path('V2.boundaries.txt').read_text().strip() == boundary, 'boundary')
lines = boundary.splitlines()
arms = {'AG': lines[0]}
for i, family in enumerate(['UNDIE', 'ECONOMY', 'ACTOR_RECEPTION', 'MORTALITY'], 1):
    arms['A'+str(i)] = next(x for x in lines if x.startswith(family+': '))
cases = {c['id']: c for c in v['Cases'] if c['id'] in ('B01','B02','B08')}
rules = v['Router']['controls']
controls = {r['id']: r['select_when'] for r in rules}
keys = list(dict.fromkeys(e['when'] for r in rules for e in r['conditional_requires']))
grid = [(f, n) for n in range(1, 6) for f in cases]
check(len(grid) == 15, 'subset')


def prompt(text, f):
    return (text+'\n\n' if text else '') + v['Instruction']+'\n'+dump(
        dict(request=cases[f]['request'], controls=controls, conditions=keys))


def basis(lock, text, f, n):
    return sha(lock + (prompt(text, f)+str(n)).encode())


def rows(stem, text, lock):
    data = {}
    path = Path(stem+'.jsonl')
    for line in path.read_bytes().splitlines() if path.exists() else []:
        r = json.loads(line)
        k = r['id'], r['run']
        if k[0] not in cases and not stem.startswith('AB_'):
            continue
        check(k in grid and k not in data and r['model'] == model and
              r['basis'] == basis(lock, text, *k), (stem,k))
        data[k] = r
    return data


samples = {}
for arm, stem, text in [('A0','V1.sol',''), ('AFULL','V2.sol',boundary)]:
    samples[arm] = rows(stem, text, Path(stem+'.lock.json').read_bytes())
    check(len(samples[arm]) == 15, arm)
mode, = sys.argv[1:]
check(mode in ('check','live','report'), 'mode')
locks = {}
for arm, text in arms.items():
    stem = 'AB_'+arm+'.sol'
    lock = dump(dict(arm=arm, model=model, base_contract='V1', v1Hash=full['v1Hash'],
                     baseline=manifest['baseline_id'], manifest=base, manifestHash=sha(Path(base).read_bytes()),
                     intervention=text, fixtures=list(cases), fixtureOracleHash=full['fixtureOracleHash'],
                     config=v['Config'], endpoint='https://api.openai.com/v1/responses')).encode()
    locks[arm] = lock
    path = Path(stem+'.lock.json')
    if path.exists():
        check(path.read_bytes() == lock, stem)
    else:
        check(not Path(stem+'.jsonl').exists() and mode != 'report', stem)
        if mode == 'live':
            with path.open('xb') as out:
                out.write(lock)
    samples[arm] = rows(stem, text, lock)
if mode == 'check':
    print('OK', full['fixtureOracleHash'], list(cases))
    sys.exit()
if mode == 'live':
    key = os.getenv('OPENAI_API_KEY') or next(line.split('=',1)[1].strip().strip(chr(34)).strip(chr(39))
        for line in Path('.env.local').read_text(encoding='utf-8-sig').splitlines() if line.startswith('OPENAI_API_KEY='))
    for f, n in grid:
        for arm, text in arms.items():
            if (f,n) in samples[arm]:
                continue
            req = urllib.request.Request('https://api.openai.com/v1/responses',
                dump(dict(v['Config'], input=prompt(text, f))).encode(),
                {'Authorization':'Bearer '+key, 'Content-Type':'application/json'})
            time = datetime.datetime.now(datetime.timezone.utc).isoformat()
            with urllib.request.urlopen(req, timeout=150) as res:
                data = json.load(res)
            r = dict(id=f, run=n, model=data.get('model'), time=time, basis=basis(locks[arm],text,f,n),
                     response=''.join(p['text'] for msg in data['output'] if msg['type']=='message'
                         for p in msg['content'] if p['type']=='output_text') if data['status']=='completed' else '')
            with open('AB_'+arm+'.sol.jsonl','ab') as out:
                out.write((dump(r)+'\n').encode())
            check(r['model']==model, r['model'])
            print(arm,f,n,flush=True)
    sys.exit()

from collections import Counter


def score(arm):
    data = samples[arm]
    check(len(data) == 15, arm)
    fixtures = {}
    hits = Counter()
    fp = Counter()
    confusion = Counter(dict(TP=0, FP=0, TN=0, FN=0))
    selected = required = covered = gold_total = 0
    mortality = {}
    for f, c in cases.items():
        need = set(c['required'].split())
        allowed = need.union(c['permitted'].split())
        expected = c['conditions'].split()
        gold = set(v['oracle'][v['Cases'].index(c)])
        votes = Counter()
        flags = Counter()
        signatures = Counter()
        for n in range(1,6):
            a = json.loads(data[f,n]['response'])
            direct, cond = a['controls'], a['conditions']
            check(set(a) <= {'controls','conditions','basis'} and direct.keys()==controls.keys()
                  and cond.keys()==set(keys) and set([*direct.values(), *cond.values()]) <= {'TRUE','FALSE'},
                  (arm,f,n,'unavailable'))
            yes = {k for k in direct if direct[k]=='TRUE'}
            active = {k for k in cond if cond[k]=='TRUE'}
            signatures[frozenset(yes),frozenset(active)] += 1
            votes.update(yes)
            flags.update(active)
            hits.update(yes & need)
            fp.update(yes - allowed)
            selected += len(yes)
            required += len(need)
            mortality[f,n] = 'MORTALITY' in yes
            closure = set(yes)
            pending = list(yes)
            while pending:
                rule = v['Router']['controls'][list(controls).index(pending.pop())]
                extra = set(rule['requires']).union(e['target'] for e in rule['conditional_requires']
                                                    if e['when'] in active) - closure
                pending.extend(extra)
                closure.update(extra)
            gold_total += len(gold)
            covered += len(closure & gold)
            for k in keys:
                confusion[('T' if (k in active)==(k in expected) else 'F')+
                          ('P' if k in active else 'N')] += 1
        fixtures[f] = dict(mode=max(signatures.values()), distinct=len(signatures),
                           direct={k:votes[k] for k in controls}, conditions={k:flags[k] for k in keys},
                           fp={k:votes[k] if k not in allowed else 0 for k in controls})
    pair = [n for n in range(1,6) if mortality['B01',n] and not mortality['B02',n]]
    return dict(hits=sum(hits.values()), required=required, recall=sum(hits.values())/required,
                precision=(selected-sum(fp.values()))/selected, unnecessary=sum(fp.values()),
                selected=selected, mean=selected/15, coverage=covered/gold_total,
                confusion=confusion, balanced=(confusion['TP']/(confusion['TP']+confusion['FN'])+
                confusion['TN']/(confusion['TN']+confusion['FP']))/2,
                stable=sum(x['mode']==5 for x in fixtures.values()), pair=len(pair), matched=pair,
                fp={k:fp[k] for k in controls}, hits_by_control={k:hits[k] for k in controls},
                fixtures=fixtures)


results = {arm:score(arm) for arm in ['A0', *arms, 'AFULL']}
a0 = results['A0']
for arm, values in results.items():
    delta = {k:values[k]-a0[k] for k in ('hits','recall','precision','unnecessary','mean',
                                         'coverage','balanced','stable','pair')}
    for group in ('fp','confusion','hits_by_control'):
        delta[group] = {k:n-a0[group][k] for k,n in values[group].items()}
    values['delta_vs_A0'] = delta
    print(arm, values['hits'],values['selected'],values['unnecessary'],round(values['precision']*100,2),
          list(values['confusion'].values()), round(values['balanced']*100,2),values['coverage'],
          [x['mode'] for x in values['fixtures'].values()],values['pair'],list(values['fp'].values()),
          [[x['direct'][k] for k in ('ACTOR_RECEPTION','MORTALITY','UNDIE','ECONOMY')] for x in values['fixtures'].values()])
report = dict(baseline=manifest['baseline_id'], subset=list(cases), runs_per_fixture=5,
              model=model, stored=['A0','AFULL'], arms=results)
output = Path('M0B_ABLATION_METRICS.json')
payload = (json.dumps(report, indent=2)+'\n').encode()
if output.exists():
    check(output.read_bytes()==payload, 'report differs')
    print('Identical')
else:
    with output.open('xb') as out:
        out.write(payload)
