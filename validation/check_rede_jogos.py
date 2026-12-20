import json,csv,hashlib,ipaddress
from pathlib import Path
from PIL import Image
R=Path(__file__).resolve().parents[1];C=R/'catalog';B=R/'baseline_5.1_delta/catalog'
def j(n,d=C):return json.loads((d/n).read_text())
def rows(n,d=C):
 with (d/n).open() as f:return list(csv.DictReader(f))
def validate():
 ac=rows('acceptance.csv');a=j('actions.json')['actions'];s=j('sources.json');n=j('navigation.json');p=j('network_policy.json');g=j('games_policy.json');b=j('background_policy.json')
 assert len(ac)==176 and len({x['id'] for x in ac})==176 and ac[:152]==rows('acceptance.csv',B)
 assert a[:94]==j('actions.json',B)['actions'] and len(a)==106==len({x['id'] for x in a})
 assert len(s)==183 and all(s[k]==v for k,v in j('sources.json',B).items())
 assert all(x['status']=='NOT_RUN' and not x['evidence'] for x in ac)
 mods={m for z in n['primary']+[n['footer']] for m in z['modules']}
 assert mods=={f'F{i:02}' for i in range(1,33)} and len(n['primary'])==11
 for x in a:
  assert not x['automatic'] and not x['approved'] and x['module'] in mods
  assert set(x['source_ids'])<=set(s) and set(x['ac_ids'])<={z['id'] for z in ac}
 assert {x['id'] for x in a[94:]}<=set(b['never_reapply']) and not set(b['never_reapply'])&set(b['reapply_allowed'])
 assert not any(p[k] for k in ['auto_select','auto_apply','auto_boot','auto_game','all_adapters','mix_providers','change_doh'])
 assert p['no_release_renew'] and p['no_tcp_global'] and p['benchmark']['min_samples_per_address']>=12
 assert g['no_ifeo'] and g['no_injection'] and g['no_anticheat_mutation'] and g['no_protected_process'] and g['no_kernel_driver'] and g['allow_target']==['Normal','AboveNormal'] and not g['auto_profile_default']
 for x in j('dns_presets.json')['presets']:
  for fam in (4,6):
   ips=x[f'ipv{fam}'];assert len(ips)==len(set(ips))==2 and all(ipaddress.ip_address(i).version==fam for i in ips)
  assert x['source'] in s
 for f in (R/'assets_rede_jogos').glob('*.png'):
  with Image.open(f) as im:im.load();assert im.format=='PNG'
 assert len(list((R/'assets_rede_jogos').glob('*.png')))==5
 # All inherited files preserved or replaced with exact historical copies; SHA inventory itself copied.
 altered={'AGENTS.md','LEIA-ME.md','MASTER_PROMPT_IGNITE_5.1.md','prompts/00_INICIAR.md','catalog/actions.json','catalog/acceptance.csv','catalog/sources.json','catalog/navigation.json','catalog/background_policy.json','catalog/flow_contract.json','catalog/release_closure.csv'}
 for line in (R/'baseline_5.1_delta/SHA256SUMS.txt').read_text().splitlines():
  h,nm=line.split('  ',1)
  path=R/nm
  if nm in altered:path=R/'baseline_5.1_delta'/('PROMPT_HISTORICO.md' if nm=='prompts/00_INICIAR.md' else nm)
  assert path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest()==h,nm
 assert all(x['status']=='BLOCKED' for x in rows('release_closure.csv'))
 assert not any(p.suffix.lower() in {'.exe','.dll','.sys','.bat','.rar'} for p in R.rglob('*') if p.is_file())
 print('PASS: 176 AC, 106 ações, 183 fontes, 32 módulos, 4 telas + atlas; 5.1 base preservada, no binários.')
if __name__=='__main__':validate()
