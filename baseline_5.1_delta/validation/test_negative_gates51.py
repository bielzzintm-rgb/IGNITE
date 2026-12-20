"""Tamper tests for active manifest/catalog in a temporary copy."""
import tempfile,shutil,json
from pathlib import Path
import check_kit as v
original=v.C
def mutate(name,ed,expected):
 with tempfile.TemporaryDirectory() as td:
  v.C=Path(td)/'catalog';shutil.copytree(original,v.C)
  # default args in validators are bound to original, redirect readers explicitly
  oldj,oldcsv=v.j,v.csvs
  v.j=lambda n,root=None:oldj(n,v.C if root is None else root)
  v.csvs=lambda n,root=None:oldcsv(n,v.C if root is None else root)
  try:
   p=v.C/name;val=json.loads(p.read_text()); ed(val);p.write_text(json.dumps(val))
   try:v.validate()
   except AssertionError as e:
    assert expected in str(e),(name,str(e),expected)
   else:raise AssertionError('tampering not detected: '+name)
  finally:v.C=original;v.j=oldj;v.csvs=oldcsv
cases=[
 ('security_provider_policy.json',lambda x:x.update(defender_optional=False),'engine gates'),
 ('security_provider_policy.json',lambda x:x.update(disable_resident_protection=True),'engine gates'),
 ('security_provider_policy.json',lambda x:x.update(windows_realtime_claim=True),'engine gates'),
 ('security_provider_policy.json',lambda x:x.update(auto_remediate=True),'engine gates'),
 ('security_provider_policy.json',lambda x:x['scan_forbidden'].remove('--move'),'no auto quarantine'),
 ('quarantine_policy.json',lambda x:x.update(restore_malware=True),'cofre gates'),
 ('quarantine_policy.json',lambda x:x['require'].remove('flush'),'transaction gates'),
 ('maintenance_policy.json',lambda x:x.update(auto_boot=True),'maintenance'),
 ('background_policy.json',lambda x:x['never_reapply'].remove('security.vault.isolate'),'boot exclusions'),
 ('actions.json',lambda x:x['actions'][-1].update(approved=True),'approval/module'),
 ('engine_manifest_example.json',lambda x:x.update(sha256='malicious-example'),'no fake package digest')]
for case in cases:mutate(*case)
print('PASS:',len(cases),'active catalog tamper cases rejected')
