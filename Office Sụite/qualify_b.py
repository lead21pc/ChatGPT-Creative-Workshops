import sys,runpy,contextlib,io,json,os,datetime,urllib.request,urllib.error,hashlib
from pathlib import Path
arm=sys.argv[1]
sys.argv=['ablation.py','report']
with contextlib.redirect_stdout(io.StringIO()):
    ab=runpy.run_path('ablation.py')
g=ab['score'].__globals__
read,sha,dump,prompt,basis,rows,v,full,cases,grid,samples,controls,keys,check=(g[k] for k in 'read sha dump prompt basis rows v full cases grid samples controls keys check'.split())
# Generalize only sample count, mean denominator and optional paired contrast.
src=Path('ablation.py').read_text()
sc=src[src.index('def score('):src.index('\nresults =')].replace('== 15','== len(grid)').replace('selected/15','selected/len(grid)').replace("if mortality['B01',n]", "if 'B01' in cases and 'B02' in cases and mortality['B01',n]")
exec(sc,g)
def select(ids):
    cases.clear()
    cases.update({c['id']:c for c in v['Cases'] if c['id'] in ids})
    grid[:]=[(f,n) for n in range(1,6) for f in cases]
def measure(stem,text):
    samples[stem]=rows(stem,text,Path(stem+'.lock.json').read_bytes())
    r=g['score'](stem)
    c=r['confusion']
    r['accuracy']=(c['TP']+c['TN'])/sum(c.values())
    r['required_by_control']={k:5*sum(k in x['required'].split() for x in cases.values()) for k in controls}
    if not {'B01','B02'}<=cases.keys(): r['pair']=r['matched']=None
    return r
def digest(p): return sha(Path(p).read_bytes())
ids=[c['id'] for c in v['Cases']]
assert len(ids)==11
for suffix in ['','_FULL']:
    s='R1_ECONOMY'+suffix
    l=read(s+'.sol.lock.json')
    m=read(s+'.metrics.json')
    assert l['candidateSHA256']==digest('R1_ECONOMY.boundary.txt')=='7628F82D59453E87E864DA9A614EACDCAAFE15972889C45F7530FFC88C4C3A53'
    assert l['boundary']==Path('R1_ECONOMY.boundary.txt').read_text().strip() and l['config']==v['Config']
    assert m['lockSHA256']==digest(s+'.sol.lock.json') and m['resultsSHA256']==digest(s+'.sol.jsonl')
    select(l['fixtures'])
    r=measure(s+'.sol',l['boundary'])
    print(s,r['fp'],r['hits'],r['coverage'])
    if suffix:
        assert list(cases)==ids
        for a,d in [('A0',measure('V1.sol','')),('R1',r)]:
            for k,x in d.items(): check(x==m[a][k],k)
if arm=='check': sys.exit()
local=['B01','B02','B04','B07']
select(ids if arm.endswith('_FULL') else local)
text='ACTOR_RECEPTION: Apply only if the requested conclusion depends on whether an actor receives a normative signal or how they interpret, believe, update on or react to it. Return FALSE when the signal is merely a fixed constraint or the actor is responding to circumstances without appraising a normative signal.'
stem=arm+'.sol'
base=measure('V1.sol','')
endpoint='https://api.openai.com/v1/responses'
lock=dump(dict(experiment=arm,baseline=ab['manifest']['baseline_id'],boundary=text,candidateSHA256=sha(text.encode()),fixtures=list(cases),runs=5,model=v['Model'],config=v['Config'],endpoint=endpoint,fixtureOracleHash=full['fixtureOracleHash'],references={p:digest(p) for p in ['V1.sol.lock.json','V1.sol.jsonl','ablation.py',__file__]},retries=0)).encode()
print(sha(text.encode()),flush=True)
with open(stem+'.lock.json','xb') as out: out.write(lock)
key=os.getenv('OPENAI_API_KEY') or next(line.split('=',1)[1].strip().strip(chr(34)).strip(chr(39)) for line in Path('.env.local').read_text(encoding='utf-8-sig').splitlines() if line.startswith('OPENAI_API_KEY='))
calls=0
with open(stem+'.jsonl','xb') as out:
    for f,n in grid:
        req=urllib.request.Request(endpoint,dump(dict(v['Config'],input=prompt(text,f))).encode(),{'Authorization':'Bearer '+key,'Content-Type':'application/json'})
        calls+=1
        try:
            with urllib.request.urlopen(req,timeout=150) as res: result=json.load(res)
        except urllib.error.HTTPError as e:
            print(e.code,json.load(e)['error'].get('code'));break
        response=''.join(p['text'] for msg in result['output'] if msg['type']=='message' for p in msg['content'] if p['type']=='output_text') if result['status']=='completed' else ''
        row=dict(id=f,run=n,model=result.get('model'),time=datetime.datetime.now(datetime.timezone.utc).isoformat(),basis=basis(lock,text,f,n),response=response)
        out.write((dump(row)+'\n').encode());out.flush()
        print(f,n,row['model'],flush=True)
        if row['model']!=v['Model']:break
records=[json.loads(x) for x in Path(stem+'.jsonl').read_bytes().splitlines()]
report=dict(lockSHA256=sha(lock),resultsSHA256=digest(stem+'.jsonl'),calls=calls,retries=0,models=[x['model'] for x in records],missing=len(grid)-len(records),unresolved=sum(not x['response'] for x in records),A0=base)
if not report['missing'] and not report['unresolved'] and set(report['models'])=={v['Model']}:
    report[arm]=measure(stem,text)
with open(arm+'.metrics.json','x') as out:json.dump(report,out,indent=2)
