import csv,json,hashlib
from pathlib import Path
from PIL import Image
R=Path(__file__).resolve().parents[1];C=R/'catalog';B=R/'baseline_5.1.1_delta/catalog'
def j(n,d=C):return json.loads((d/n).read_text())
def r(n,d=C):return list(csv.DictReader((d/n).open()))
a=j('actions.json')['actions']; old=j('actions.json',B)['actions'];ac=r('acceptance.csv');oa=r('acceptance.csv',B);s=j('sources.json');n=j('navigation.json')
assert len(a)==117==len({x['id'] for x in a})
assert len(ac)==212==len({x['id'] for x in ac})
assert all(x['id']==y['id'] for x,y in zip(a,old))
assert all(x['id']==y['id'] for x,y in zip(ac,oa))
allowed={'power.profile.preview','power.profile.maximum','power.parking.profile','tuning.official.handoff','tuning.capability','drivers.open.official','drivers.scan.offers','drivers.missing.offer','drivers.update.selected','monitor.realtime','cpu.process.snapshot'}
assert {x['id'] for x,y in zip(a,old) if x!=y}==allowed
assert {x['id'] for x,y in zip(ac,oa) if x!=y}=={'AC49','AC50','AC51','AC56','AC67','AC86','AC97'}
assert len(s)==215 and all(s[k]==v for k,v in j('sources.json',B).items())
assert len(n['primary'])==11 and {m for x in n['primary']+[n['footer']] for m in x['modules']}=={f'F{k:02}' for k in range(1,33)}
assert all(x['status']=='NOT_RUN' and not x['evidence'] for x in ac)
for x in a:
 assert not x['approved'] and not x['automatic']
 assert set(x['source_ids'])<=set(s) and set(x['ac_ids'])<={y['id'] for y in ac}
assert {x['id'] for x in a if x['mode']=='retired'}=={'tuning.official.handoff','drivers.open.official'}
p=j('power_profiles.json');t=j('tuning_policy.json');d=j('driver_policy.json');f=j('driver_feed_policy.json');m=j('metrics_policy.json');b=j('background_policy.json');u=j('ui_icons.json');h=j('function_help.json')
assert p['no_external_tool'] and p['no_fixed_ghz'] and not p['approved_profiles']
assert not t['cpu_hardware_write'] and not t['external_handoff'] and not t['kernel_driver_added']
assert not d['wua_required'] and not d['auto_reenable_wua'] and not d['approved_install_actions']
assert not f['configured'] and f['public_key'] is None and f['manifest_url'] is None
assert j('driver_manifest_example.json')['configured'] is False
assert j('driver_manifest_schema.json')['properties']['configured']['const'] is True
assert m['ui_atomic'] and not m['allow_out_of_order'] and m['invalid']=='N/D' and m['fast_ttl_ms']>=m['age_p95_target_ms']
assert set(h['actions'])=={x['id'] for x in a} and set(h['areas'])==set(u['nav'])
assert all(v['description'] and v['does_not'] and v['requirements'] and v['sources'] for v in h['actions'].values())
assert u['nav']['Drivers']=='hard-drive-download' and u['nav']['Gaming']=='gamepad-2'
assert not set(b['reapply_allowed'])&set(b['never_reapply'])
assert {x['id'] for x in a[len(old):]}<=set(b['never_reapply'])
assert all(x['status']=='BLOCKED' for x in r('release_closure.csv'))
for f in j('visual_manifest_55.json')['new']:
 with Image.open(R/f) as img:img.load();assert img.format=='PNG'
assert len(j('visual_manifest_55.json')['new'])==9
assert not any(x.suffix.lower() in {'.exe','.dll','.sys','.bat','.rar'} for x in R.rglob('*') if x.is_file())
print('PASS: 117 ações, 212 AC, 215 fontes, 32 módulos, 8 telas + atlas; 5.1.1 preservada; sem aprovações falsas.')
