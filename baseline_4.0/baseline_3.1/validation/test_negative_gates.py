from pathlib import Path
from tempfile import TemporaryDirectory
import shutil,subprocess,json,sys
R=Path(__file__).resolve().parents[1]
cases=[
('ação aprovada','actions.json',lambda x:x['actions'][0].__setitem__('approved',True)),
('driver autorizado','driver_policy.json',lambda x:x['approved_install_actions'].append('drivers.update.selected')),
('guia duplicada','navigation.json',lambda x:x['primary'].append(x['primary'][0])),
('perfil máximo aprovado','power_profiles.json',lambda x:x['approved_profiles'].append('maximum_ac')),
('app aprovado','app_removal_policy.json',lambda x:x['approved_targets'].append('Edge')),
('driver 28 mal classificado','driver_policy.json',lambda x:x['missing_detection'].__setitem__('code_28','device_problem')),
('seleção sem exclusões','debloat_categories.json',lambda x:x['selection'].__setitem__('preserve_manual_exclusions',False)),
('contraste inválido','design_tokens.json',lambda x:x['contrast'].__setitem__('on_primary','#FFFFFF')),
('parking no ciclo','flow_contract.json',lambda x:x['rules'].remove('no power profile/core parking mutation in one-click cycle')),
]
with TemporaryDirectory() as temp:
 for label,file,change in cases:
  r=Path(temp)/'kit';shutil.copytree(R,r)
  p=r/'catalog'/file;obj=json.loads(p.read_text());change(obj);p.write_text(json.dumps(obj))
  result=subprocess.run([sys.executable,str(r/'validation/check_kit.py')],capture_output=True,text=True)
  assert result.returncode==1 and 'FAIL:' in result.stdout,(label,result.stdout,result.stderr)
  print('PASS — rejeitou',label)
  shutil.rmtree(r)
