import json,csv,sys,hashlib
from pathlib import Path
from PIL import Image
R=Path(__file__).resolve().parents[1]; C=R/'catalog'; B=R/'baseline_4.0/catalog'
def j(n,root=C):return json.loads((root/n).read_text())
def csvs(n,root=C):
 with (root/n).open() as f:return list(csv.DictReader(f))
def check(ok,msg):
 if not ok:raise AssertionError(msg)
def validate():
 a=j('actions.json')['actions'];ac=csvs('acceptance.csv');s=j('sources.json');nav=j('navigation.json');b=j('background_policy.json');q=j('quarantine_policy.json');p=j('security_provider_policy.json');m=j('maintenance_policy.json')
 ids={x['id'] for x in ac}
 check(len(ac)==len(ids)==152 and ids=={f'AC{i:02}' for i in range(1,153)},'AC sequence')
 check(ac[:110]==csvs('acceptance.csv',B),'base AC unchanged')
 check(a[:59]==j('actions.json',B)['actions'],'base actions unchanged')
 check(len(a)==len({x['id'] for x in a})==94,'unique actions')
 check(len(s)==161 and all(x['url'].startswith('https://') for x in s.values()),'sources')
 check(all(s[k]==v for k,v in j('sources.json',B).items()),'base sources unchanged')
 check(all(x['status']=='NOT_RUN' and not x['evidence'] for x in ac),'no fictional approvals')
 modules={v for g in nav['primary']+[nav['footer']] for v in g['modules']}
 check(modules=={f'F{i:02}' for i in range(1,31)} and len(nav['primary'])==10,'30 modules in 10 areas')
 check(len(nav['health_children'])==5 and nav['header']==j('navigation.json',B)['header'],'UX')
 for x in a:
  check(x['approved'] is False and x['automatic'] is False and x['module'] in modules,'approval/module '+x['id'])
  check(set(x['ac_ids'])<=ids and set(x['source_ids'])<=set(s),'xref '+x['id'])
 check({x['id'] for x in a[59:]}<=set(b['never_reapply']) and not set(b['reapply_allowed'])&set(b['never_reapply']),'boot exclusions')
 check(p['provider_independent_of_defender'] and p['defender_optional'] and not any(p[k] for k in ('windows_realtime_claim','register_wsc','disable_resident_protection','auto_remediate','auto_run_boot','scan_upload')),'engine gates')
 check({'--remove','--move','--copy'}<=set(p['scan_forbidden']),'no auto quarantine')
 check(q['engine']=='ClamAV' and q['risk']=='R2' and not q['auto'] and not q['restore_malware'],'cofre gates')
 check({'encrypted_verified_copy','flush','revalidate_identity','safe_handle_removal','readback'}<=set(q['require']),'transaction gates')
 check(not m['auto_boot'] and not m['auto_one_click'] and 'verify DISM' in m['repair_order'],'maintenance')
 check(all(x['status']=='BLOCKED' for x in csvs('release_closure.csv')),'release not approved')
 check(all(x['status']=='NOT_RUN' for x in csvs('security_homologation.csv')),'homologation not run')
 check(j('engine_manifest_example.json')['sha256'] is None,'no fake package digest')
 vm=j('visual_manifest.json');paths=set(vm['individual'])|{vm['atlas']}
 check(len(vm['individual'])==12 and paths=={x.name for x in (R/'assets').glob('*.png')},'visual inventory')
 for f in paths:
  with Image.open(R/'assets'/f) as img:
   img.load(); check(img.format=='PNG' and (f==vm['atlas'] or img.size==(1440,900)),f)
 for path in ('AGENTS.md','LEIA-ME.md','MASTER_PROMPT_IGNITE_5.1.md','prompts/00_INICIAR.md','.agents/skills/ignite-release-gate/SKILL.md','docs/03_MOTORES_SEGURANCA.md','docs/04_QUARENTENA_E_RECUPERACAO.md','baseline_4.0/MASTER_PROMPT_IGNITE_4.0.md','baseline_5.1_preliminar/PROMPT_EXECUCAO_AUDITADA_4.0.md'):
  check((R/path).is_file(),path)
 # Every baseline file in its original signed-hash inventory stays exact.
 for ln in (R/'baseline_4.0/SHA256SUMS.txt').read_text().splitlines():
  if not ln.strip():continue
  digest,name=ln.split(maxsplit=1); name=name.strip().lstrip('*')
  path=R/'baseline_4.0'/name
  check(path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest()==digest,'baseline hash '+name)
 print('PASS — 152 AC, 94 actions, 161 sources, 30 modules, 12 PNGs + atlas; intact baseline hashes; static checks only.')
if __name__=='__main__':validate()
