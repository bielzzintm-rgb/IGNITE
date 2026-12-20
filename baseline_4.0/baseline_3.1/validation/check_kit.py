from pathlib import Path
import csv, json, re, sys
ROOT=Path(__file__).resolve().parents[1]
errors=[]
def check(cond,msg):
    if not cond: errors.append(msg)
required=['AGENTS.md','LEIA-ME.md','docs/01_PRODUCT.md','docs/02_ARCHITECTURE.md','docs/03_SAFETY.md','docs/04_REGISTRY.md','docs/05_COMPATIBILITY.md','docs/06_DESIGN.md','docs/07_BENCHMARK.md','docs/08_RELEASE.md','docs/09_TEST_PLAN.md','docs/10_ACCEPTANCE.md','docs/11_STATUS.md','docs/12_SOURCES.md','docs/13_AUDIT.md','docs/14_SCREEN_MAP.md','prompts/00_START.md','.agents/skills/ignite-audit/SKILL.md','assets/01_dashboard.png','assets/02_workload.png']
required += ['docs/15_WORKLOAD.md','docs/16_SIGNING.md','docs/17_FINAL_AUDIT.md','docs/18_DEPENDENCY_GATE.md','docs/19_SCORECARD.md','catalog/navigation.json','reference/README.md']
required += ['MASTER_PROMPT_IGNITE.md','.agents/skills/context-governor/SKILL.md','brand/01_brand_reference.png','brand/02_concept_dashboard.png'] + [str(p.relative_to(ROOT)) for p in sorted(list((ROOT/'docs').glob('2[1-9]_*.md'))+list((ROOT/'docs').glob('3[0-3]_*.md')))]
check(len(list((ROOT/'docs').glob('2[1-9]_*.md'))+list((ROOT/'docs').glob('3[0-3]_*.md')))==13,'revision docs missing')
required += ['catalog/power_profiles.json','catalog/app_removal_policy.json','catalog/release_closure.csv','scripts/Invoke-ReleaseEvidence.ps1','reference/Contracts31/Contracts31.csproj','reference/Contracts31/Contracts.cs','reference/Contracts31/Program.cs','validation/test_contracts31.py','docs/20_DELIVERY_GATE.md']
for f in required: check((ROOT/f).is_file(),f'missing {f}')
sources=json.loads((ROOT/'catalog/sources.json').read_text(encoding='utf-8'))
actions=json.loads((ROOT/'catalog/actions.json').read_text(encoding='utf-8'))['actions']
reg=json.loads((ROOT/'catalog/registry_policy.json').read_text(encoding='utf-8'))
with (ROOT/'catalog/acceptance.csv').open(encoding='utf-8',newline='') as f: ac=list(csv.DictReader(f))
acids={a['id'] for a in ac}; check(len(acids)==len(ac)==76,'AC count/uniqueness')
check(all(a['status']=='NOT_RUN' and not a['evidence'] for a in ac),'AC status must not claim runtime results')
check(len({a['id'] for a in actions})==len(actions),'duplicate action ID')
check({a['module'] for a in actions}=={f'F{i:02}' for i in range(1,21)},'module coverage')
check(all(v['url'].startswith('https://') for v in sources.values()),'source URL format')
for a in actions:
    check(set(a['source_ids'])<=sources.keys(),f"source reference {a['id']}")
    check(set(a['ac_ids'])<=acids and bool(a['ac_ids']),f"AC reference {a['id']}")
    check(a['approved'] is False and a['automatic'] is False,f"unexpected authorization {a['id']}")
    check(a['risk'] in {'R0','R1','R2'} and a['mode'] in {'read_only','candidate'},f"invalid mode {a['id']}")
    check((a['risk']=='R0')==(a['mode']=='read_only'),f"risk mismatch {a['id']}")
    check(a['risk']!='R2' or a['rollback']=='none',f"false rollback {a['id']}")
    check(not ({'command','script','arguments','registry_path'} & a.keys()),f"executable payload {a['id']}")
check(reg['default']=='deny_write' and reg['approved_write_keys']==[],'registry write enabled')
check(all(set(a['source_ids'])<=sources.keys() for a in reg['areas']),'registry source reference')
check(len(list((ROOT/'prompts').glob('*.md')))==8,'phase prompt count')
nav=json.loads((ROOT/'catalog/navigation.json').read_text())
modules=[m for g in nav['primary']+[nav['footer']] for m in g['modules']]
check(len(nav['primary'])==9 and len(modules)==20 and set(modules)=={f'F{i:02}' for i in range(1,21)},'navigation coverage')
# Visual delivery gate: Python standard library only; full decoding additionally checked at packaging.
manifest=json.loads((ROOT/'catalog/visual_manifest.json').read_text(encoding='utf-8'))
visuals=manifest['screens']; ids=[v['id'] for v in visuals]; paths=[v['path'] for v in visuals]+[manifest['overview']]
check(len(ids)==37 and set(ids)=={f'F{i:02}' for i in range(1,21)}|{'WB01','DB01','DR01','OP01','OP02','OP03','CP01','CP02','DR02','DR03','DR04','DR05','DB02','AP01','TH01','TH02','TH03'},'visual module coverage')
check(len(set(paths))==38,'visual path uniqueness')
check({p.relative_to(ROOT).as_posix() for p in (ROOT/'assets').glob('*.png')}==set(paths),'visual PNG inventory mismatch')
for v in visuals:
    expected=next((g['title'] for g in nav['primary']+[nav['footer']] if v['id'] in g['modules'] or set(v.get('modules',[])) & set(g['modules'])),None)
    check(v['area']==expected,f"visual navigation mismatch {v['id']}")
for p in paths:
    f=ROOT/p
    check(f.is_file() and f.read_bytes()[:8]==b'\x89PNG\r\n\x1a\n',f'missing or invalid PNG {p}')
check((ROOT/'docs/20_DELIVERY_GATE.md').is_file(),'delivery gate missing')
check(acids=={f'AC{i:02}' for i in range(1,77)},'AC sequence')
check(len(actions)==48,'action count')
check(len(sources)==98,'source count')
driver=json.loads((ROOT/'catalog/driver_policy.json').read_text())
check(driver['default']=='read_only' and driver['approved_install_actions']==[],'driver policy authorization')
check({'unsigned packages','arbitrary URLs','driver store delete','force install','bulk unattended update','firmware/BIOS','security bypass','install while game or stream running'}<=set(driver['prohibited']),'driver exclusion incomplete')
debloat=json.loads((ROOT/'catalog/debloat_categories.json').read_text())
action_ids={a['id'] for a in actions}
check(debloat['default']=='preview_only' and len(debloat['groups'])==7,'debloat categories')
check(all(set(g['actions'])<=action_ids for g in debloat['groups']),'debloat action references')
flow=json.loads((ROOT/'catalog/flow_contract.json').read_text())
check('no drivers/tuning in one-click cycle' in flow['rules'],'flow exclusion')
check('journal before write' in flow['rules'],'flow journal')
check('no power profile/core parking mutation in one-click cycle' in flow['rules'],'parking and energy excluded from cycle')
check([g['title'] for g in nav['primary']]==['Início','CPU','Desempenho','Gaming','Debloat','Aplicativos','Drivers','Sistema','Recuperação'],'navigation titles/order')
for v in manifest['brand_refs']:
    check((ROOT/v).is_file() and (ROOT/v).read_bytes()[:8]==b'\x89PNG\r\n\x1a\n',f'brand PNG missing {v}')
check(len(list((ROOT/'brand').glob('*.png')))==2,'brand inventory')
for a in actions:
    if a['module']=='F20':check(a['risk']=='R0','tuning mutation present')
    if a['id']=='drivers.update.selected':check(a['risk']=='R2' and a['mode']=='candidate','driver install gate')

# 3.1 gates and contrast of defined text tokens, not full accessibility.
def load_json(name):return json.loads((ROOT/'catalog'/name).read_text())
power=load_json('power_profiles.json')
check(power['default']=='read_only' and power['approved_profiles']==[],'power authorization')
maximum=next(x for x in power['profiles'] if x['id']=='maximum_ac')
check(maximum['not_parking'] and maximum['dc_unchanged'] and maximum['automatic'] is False,'maximum profile invariants')
check(maximum['settings']['PROCTHROTTLEMIN']==maximum['settings']['PROCTHROTTLEMAX']==100 and maximum['settings']['PERFEPP']==0 and 'CPMINCORES' not in maximum['settings'],'maximum profile values')
check(power['parking_separate']['explicit_only'] and power['parking_separate']['not_in_maximum_profile'],'parking permission')
app=load_json('app_removal_policy.json')
check(app['default']=='inventory_only' and app['approved_targets']==[] and {'WebView2','forced Edge uninstall','region spoofing','folder delete'}<=set(app['never']),'app protection')
missing=driver['missing_detection']
check(missing['code_28']=='missing_driver' and missing['code_1']=='not_configured' and all(missing[k] for k in ('present_device_required','status_valid_required','dn_has_problem_required','offer_source_separate')),'driver classification')
selection=debloat['selection']
check(selection['default']=='none' and all(selection[k] for k in ('preserve_manual_exclusions','requires_preview','risk_R2_individual_confirmation','invalidate_on_inventory_change','protected_or_unknown_never_eligible')),'debloat selection safety')
check(nav['primary'][1]['modules']==['F02','F20'] and nav['primary'][5]['modules']==['F12'],'dedicated navigation')
check(set(nav['dashboard_excludes'])=={'core parking map','core parking controls','energy controls','tuning controls'},'dashboard exclusions')
check(nav['cpu_children']==['Visão geral CPU','Estacionamento','Energia','Overclock e tuning'],'CPU tabs')
check(nav['drivers_children']==['Visão geral','Ausentes','Atualizações','Problemas','Histórico'],'driver tabs')
design=load_json('design_tokens.json')
check(design['theme_order']==['purple','dark','light','contrast'] and design['default_theme']=='purple' and design['system_high_contrast_override'],'theme contract')
def lum(h):
    rgb=[int(h[i:i+2],16)/255 for i in (1,3,5)]
    return sum(w*(v/12.92 if v<=0.04045 else ((v+.055)/1.055)**2.4) for w,v in zip((.2126,.7152,.0722),rgb))
def ratio(a,b):
    x,y=sorted((lum(a),lum(b)));return (y+.05)/(x+.05)
for theme in design['theme_order']:
    c=design[theme]
    for fg in ('text','muted','secondary','success','warning','error'):
        check(ratio(c[fg],c['surface'])>=4.5,f'text contrast {theme} {fg}')
    check(ratio(c['on_primary'],c['action_background'])>=4.5,f'button contrast {theme}')
check(design['contrast']['background']=='#000000' and design['contrast']['action_background']=='#FFFFFF' and design['contrast']['on_primary']=='#000000','high contrast colors')
with (ROOT/'catalog/release_closure.csv').open(encoding='utf-8',newline='') as f:closure=list(csv.DictReader(f))
check([x['ac_id'] for x in closure]==[f'AC{i}' for i in range(72,77)] and all(x['status']=='BLOCKED' and x['bloqueador'] and x['evidencia_exigida'] for x in closure),'closure status')
screen_map=(ROOT/'docs/14_SCREEN_MAP.md').read_text()
check(all(v['path'] in screen_map for v in visuals),'visual documentation missing')
print(f'{len(visuals)} individual visual references + 1 atlas checked.')
print(f'{len(required)} required paths checked; {len(actions)} action definitions; {len(ac)} AC; {len(sources)} source entries; 20 modules; 8 prompts.')
if errors:
    print('FAIL: '+ '\n'.join(errors)); sys.exit(1)
print('PASS: static checks only. No Windows code, runtime, security or hardware tests executed.')
