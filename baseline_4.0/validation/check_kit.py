from pathlib import Path
import json,csv,sys
from PIL import Image
R=Path(__file__).resolve().parents[1];C=R/'catalog'
def read(n):return json.loads((C/n).read_text())
def fail(ok,msg):
    if not ok:raise SystemExit('FAIL: '+msg)
def validate():
    s=read('sources.json'); a=read('actions.json'); nav=read('navigation.json')
    with (C/'acceptance.csv').open() as f:ac=list(csv.DictReader(f))
    ids={x['id'] for x in ac}
    fail(len(ids)==len(ac)==110 and ids=={f'AC{i:02}' for i in range(1,111)},'AC completeness')
    fail(all(x['status']=='NOT_RUN' and not x['evidence'] for x in ac),'no fabricated approvals')
    fail(len(s)==126 and all(x['url'].startswith('https://') for x in s.values()),'source count/format')
    modules={m for g in nav['primary']+[nav['footer']] for m in g['modules']}
    fail(len(nav['primary'])==9 and len(nav['regions'])==3 and modules=={f'F{i:02}' for i in range(1,26)},'navigation')
    fail(nav['header']==['CPU','GPU','RAM','Disco','Processos'] and nav['icons']['Gaming']=='gamepad-2','header/gamepad')
    acts=a['actions'];fail(len({x['id'] for x in acts})==len(acts)==59,'action count and uniqueness')
    for x in acts:
        fail(x['module'] in modules and x['approved'] is False and x['automatic'] is False,'candidate action authorization '+x['id'])
        fail(set(x['source_ids'])<=set(s) and set(x['ac_ids'])<=ids,'action reference '+x['id'])
        fail(x['risk'] in {'R0','R1','R2'},'risk')
    g=read('tuning_policy.json');b=read('background_policy.json');u=read('update_policy.json');d=read('driver_policy.json')
    fail(not g['approved_operations'] and not any(g[k] for k in ['cpu_hardware_write','gpu_manual_values','gpu_on_boot','gpu_one_click','firmware_or_msr','kernel_driver_added']),'tuning gates')
    fail(not d['approved_install_actions'] and not b['agent_elevated'] and not b['startup_default'] and not b['reapply_default'],'driver/background approvals')
    fail(not set(b['reapply_allowed'])&set(b['never_reapply']) and {'app.update.install','gpu.vendor.tuning.auto','drivers.update.selected'}<=set(b['never_reapply']),'boot R2 exclusion')
    fail(not u['configured'] and u['feed_url'] is None and u['pinned_manifest_key'] is None and not u['auto_install'] and not u['auto_download_default'],'update endpoint and authorization')
    v=read('visual_manifest.json');paths=set(v['individual'])|{v['atlas']};actual={p.name for p in (R/'assets').glob('*.png')}
    fail(v['prototype_only'] and len(v['individual'])==21 and actual==paths,'visual inventory')
    for p in (R/'assets').glob('*.png'):
        with Image.open(p) as im:im.load();fail(im.format=='PNG' and (p.name=='00_atlas.png' or im.size==(1440,900)),p.name)
    for p in ['AGENTS.md','MASTER_PROMPT_IGNITE_4.0.md','LEIA-ME.md','docs/00_DOSSIE_RECEBIDO.txt','docs/12_MAPA_VISUAL.md','baseline_3.1/catalog/acceptance.csv','baseline_3.1/scripts/Invoke-ReleaseEvidence.ps1','reference/contracts_v4.py','validation/test_contracts_v4.py']:
        fail((R/p).is_file(),'missing '+p)
    print('PASS 110 AC, 59 actions, 126 sources, 25 modules, 9 areas + settings, 21 mockups + atlas. Static only.')
if __name__=='__main__':validate()
