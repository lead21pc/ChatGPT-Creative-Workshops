import contextlib, io, runpy, sys, json, datetime, urllib.request, os
from pathlib import Path

# Replay the original integrity checks and scorer without changing the harness.
mode, = sys.argv[1:]
sys.argv = ['ablation.py', 'report']
with contextlib.redirect_stdout(io.StringIO()):
    ab = runpy.run_path('ablation.py')
score = ab['score']
g = score.__globals__
check, sha, dump, prompt, basis, rows = (g[k] for k in 'check sha dump prompt basis rows'.split())
v, full, cases, grid, samples = (g[k] for k in 'v full cases grid samples'.split())
check([samples_id for samples_id in cases] == ['B01','B02','B08'], 'order')
check([ab['results'][k]['fp']['ECONOMY'] for k in ('A0','A2')] == [3,15], 'comparison')
guard = next(c for c in v['Cases'] if c['id']=='B05')
check(guard['required']=='ECONOMY' and v['oracle'][v['Cases'].index(guard)]==['ECONOMY'], 'guard')
cases['B05'] = guard
grid.extend(('B05',n) for n in range(1,6))
baseline = rows('V1.sol','',Path('V1.sol.lock.json').read_bytes())
check(len(baseline)==20, 'baseline')
name = 'R1_ECONOMY'
stem = name+'.sol'
candidate = Path(name+'.boundary.txt').read_bytes()
text = candidate.decode().strip()
check(not any(k in text.lower() for k in ('rescue','attention','b01','b02','b08','b05','oracle','required','permitted')), 'leak')
for f in cases:
    check(prompt(text,f)==text+'\n\n'+prompt('',f), 'V1')
endpoint = 'https://api.openai.com/v1/responses'
refs = {p:sha(Path(p).read_bytes()) for p in ['M0B_BASELINE_CURRENT.json','V1.sol.lock.json',
    'V1.sol.jsonl','AB_A2.sol.lock.json','AB_A2.sol.jsonl','M0B_ABLATION_METRICS.json','ablation.py']}
lock = dump(dict(repair=name, baseline=ab['manifest']['baseline_id'], model=v['Model'],
    boundary=text, candidateSHA256=sha(candidate), fixtureOracleHash=full['fixtureOracleHash'],
    config=v['Config'], endpoint=endpoint, comparisons=refs, fixtures=list(cases), runs=5)).encode()
path = Path(stem+'.lock.json')
if mode=='lock':
    check(not Path(stem+'.jsonl').exists(), 'existing runs')
    with path.open('xb') as out:
        out.write(lock)
check(path.read_bytes()==lock, 'lock drift')
print(sha(candidate),full['fixtureOracleHash'],flush=True)
data = rows(stem,text,lock)
if mode=='live':
    key = os.getenv('OPENAI_API_KEY') or next(line.split('=',1)[1].strip().strip(chr(34)).strip(chr(39))
        for line in Path('.env.local').read_text(encoding='utf-8-sig').splitlines() if line.startswith('OPENAI_API_KEY='))
    for f,n in grid:
        if (f,n) in data:
            continue
        req = urllib.request.Request(endpoint,dump(dict(v['Config'],input=prompt(text,f))).encode(),
            {'Authorization':'Bearer '+key,'Content-Type':'application/json'})
        time = datetime.datetime.now(datetime.timezone.utc).isoformat()
        with urllib.request.urlopen(req,timeout=150) as res:
            result = json.load(res)
        response = ''.join(p['text'] for msg in result['output'] if msg['type']=='message'
            for p in msg['content'] if p['type']=='output_text') if result['status']=='completed' else ''
        row = dict(id=f,run=n,model=result.get('model'),time=time,basis=basis(lock,text,f,n),response=response)
        with open(stem+'.jsonl','ab') as out:
            out.write((dump(row)+'\n').encode())
        check(row['model']==v['Model'], 'model drift')
        print(f,n,flush=True)
