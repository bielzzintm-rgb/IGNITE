import csv,json
from pathlib import Path
from PIL import Image
R=Path(__file__).resolve().parents[1];C=R/'catalog';B=R/'baseline_5.5_delta/catalog'
def j(n,d=C):return json.loads((d/n).read_text())
def r(n,d=C):return list(csv.DictReader((d/n).open()))
a=j('actions.json')['actions'];old=j('actions.json',B)['actions'];ac=r('acceptance.csv');oa=r('acceptance.csv',B);s=j('sources.json');n=j('navigation.json')
assert len(a)==127==len({x['id'] for x in a})
assert len(ac)==245==len({x['id'] for x in ac}) and ac[:212]==oa
assert [x['id'] for x in a[:117]]==[x['id'] for x in old]
changed={x['id'] for x,y in zip(a,old) if x!=y}
assert changed=={'service.inspect','debloat.selection.preview','drivers.scan.offers','drivers.catalog.refresh','drivers.sources.inspect','power.profile.maximum','cpu.frequency.inspect','registry.inspect'},changed
assert len(s)==233 and all(s[k]==v for k,v in j('sources.json',B).items())
assert len(n['primary'])==11 and {m for x in n['primary']+[n['footer']] for m in x['modules']}=={f'F{k:02}' for k in range(1,33)}
assert all(x['status']=='NOT_RUN' and not x['evidence'] for x in ac)
for x in a:
 assert not x['approved'] and not x['automatic']
 assert set(x['source_ids'])<=set(s) and set(x['ac_ids'])<={y['id'] for y in ac}
assert {x['id'] for x in a if x['mode']=='retired'}=={'tuning.official.handoff','drivers.open.official'}
p=j('service_selection_policy.json');k=j('service_candidates_60.json');drv=j('driver_policy.json');feed=j('driver_feed_policy.json');reg=j('registry_policy.json');sys=j('system_energy_policy.json');h=j('function_help.json');bg=j('background_policy.json')
assert len(k['entries'])==30 and not k['approved_ids'] and all(not x['approved'] for x in k['entries'])
assert not p['default_services_write_allowlist'] and p['no_enable_on_noop'] and p['manual_exclusions_preserved']
assert 'protected' in p['blocked_states'] and p['native_disable_risk']=='R2'
assert drv['default_query_provider']=='ignite_signed_catalog' and not drv['fallback_to_wua'] and drv['wua_calls_default_scan']==0 and drv['wua_advanced_opt_in_per_scan']
assert not feed['configured'] and not feed['wua_implicit_fallback'] and feed['manifest_url'] is None and feed['public_key'] is None
assert not reg['approved_write_keys'] and next(x for x in reg['areas'] if x['id']=='svchost_grouping')['mode']=='read_only'
assert sys['svchost']['no_release_write'] and not sys['hibernate']['automatic'] and not sys['hibernate']['one_click']
assert set(h['actions'])=={x['id'] for x in a} and all(x.get('display_risk') for x in h['actions'].values())
assert {x['id'] for x in a[117:]}<=set(bg['never_reapply']) and not set(bg['never_reapply'])&set(bg['reapply_allowed'])
assert all(x['status']=='BLOCKED' for x in r('release_closure.csv'))
assert len(j('visual_manifest_60.json')['new'])==8
for f in j('visual_manifest_60.json')['new']:
 with Image.open(R/f) as img:img.load();assert img.format=='PNG'
scripts={x.relative_to(R).as_posix() for x in R.rglob('*') if x.is_file() and x.suffix.lower() in {'.exe','.dll','.sys','.bat','.ps1','.rar','.cmd','.psm1'}}
assert scripts=={'baseline_4.0/baseline_3.1/scripts/Invoke-ReleaseEvidence.ps1'},scripts # exact inherited evidence script; baseline hash verified by runner
assert (R/'docs/16_AUDITORIA_ANEXOS.md').is_file() and (R/'docs/17_REGISTRO_ENERGIA_REFERENCIAS.md').is_file() and (R/'docs/18_DRIVERS_FONTE_INDEPENDENTE.md').is_file()
print('PASS: 127 ações; 245 AC; 233 fontes; 30 hints, 32 módulos, 7 PNG+atlas; base 212 AC intacta, registros read-only e fonte independente padrão; sem binários/scripts anexados.')
