"""Tamper checks isolated in a temp copy, never modifying the real kit."""
from pathlib import Path
import shutil,tempfile,subprocess,json,sys
R=Path(__file__).resolve().parents[1]
cases=[
 ('actions.json',lambda x:x['actions'][0].__setitem__('approved',True)),
 ('tuning_policy.json',lambda x:x.__setitem__('cpu_hardware_write',True)),
 ('tuning_policy.json',lambda x:x.__setitem__('gpu_on_boot',True)),
 ('driver_policy.json',lambda x:x['approved_install_actions'].append('drivers.update.selected')),
 ('background_policy.json',lambda x:x['reapply_allowed'].append('gpu.vendor.tuning.auto')),
 ('update_policy.json',lambda x:x.__setitem__('auto_install',True)),
 ('update_policy.json',lambda x:x.__setitem__('feed_url','https://fake.invalid')),
 ('navigation.json',lambda x:x['header'].pop()),
 ('actions.json',lambda x:x['actions'][0]['source_ids'].append('S9999')),
]
with tempfile.TemporaryDirectory() as tmp:
 t=Path(tmp)/'kit';shutil.copytree(R,t,ignore=shutil.ignore_patterns('__pycache__'))
 for fn,edit in cases:
  p=t/'catalog'/fn;before=p.read_text();x=json.loads(before);edit(x);p.write_text(json.dumps(x))
  result=subprocess.run([sys.executable,str(t/'validation/check_kit.py')],capture_output=True,text=True)
  assert result.returncode!=0 and 'FAIL:' in result.stdout+result.stderr,fn
  p.write_text(before)
print(f'PASS: {len(cases)} tamper cases rejected')
