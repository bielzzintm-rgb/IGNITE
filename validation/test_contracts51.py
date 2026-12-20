import sys, unittest
from dataclasses import replace
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'reference'))
from contracts51 import *
class Contracts(unittest.TestCase):
 def test_independent(self):
  self.assertEqual(capability(Engine(defender_active=False)),'ready')
  self.assertEqual(capability(Engine(defender_active=True)),'ready')
 def test_version(self):self.assertEqual(capability(Engine(supported_version=False)),'blocked')
 def test_missing_package(self):self.assertEqual(capability(Engine(package_verified=False)),'blocked')
 def test_license(self):self.assertEqual(capability(Engine(license_approved=False)),'blocked')
 def test_rid(self):self.assertEqual(capability(Engine(rid_supported=False)),'blocked')
 def test_db_invalid(self):self.assertEqual(capability(Engine(db_valid=False)),'blocked')
 def test_stale(self):self.assertEqual(capability(Engine(db_age_hours=49)),'limited')
 def test_boundary(self):self.assertEqual(capability(Engine(db_age_hours=48)),'ready')
 def test_clock(self):self.assertEqual(capability(Engine(db_age_hours=-1)),'blocked')
 def test_clean_scope(self):self.assertEqual(scan_status(0),'no_detections_in_scope')
 def test_detection(self):self.assertEqual(scan_status(1,achados=1),'detections')
 def test_code1_without_evidence(self):self.assertEqual(scan_status(1),'inconclusive')
 def test_code2(self):self.assertEqual(scan_status(2),'inconclusive')
 def test_partial(self):self.assertEqual(scan_status(1,achados=1,skipped=2),'partial')
 def test_skip_zero(self):self.assertEqual(scan_status(0,skipped=1),'inconclusive')
 def test_truncated(self):self.assertEqual(scan_status(0,truncated=True),'inconclusive')
 def test_cancel(self):self.assertEqual(scan_status(0,completed=False),'inconclusive')
 def test_uncorrelated(self):self.assertEqual(scan_status(1,achados=1,correlated=False),'inconclusive')
 def test_inconsistent(self):self.assertEqual(scan_status(0,achados=1),'inconclusive')
 def test_error(self):self.assertEqual(scan_status(0,errors=1),'inconclusive')
 def test_unknown_exit(self):self.assertEqual(scan_status(3),'inconclusive')
 def identity(self):return dict.fromkeys(REQUIRED_IDENTITY,True)
 def test_quarantine_allowed(self):self.assertTrue(quarantine_gate(Engine(),True,True,self.identity()))
 def test_quarantine_stale(self):self.assertFalse(quarantine_gate(Engine(db_age_hours=49),True,True,self.identity()))
 def test_quarantine_unconfirmed(self):self.assertFalse(quarantine_gate(Engine(),False,True,self.identity()))
 def test_quarantine_no_consent(self):self.assertFalse(quarantine_gate(Engine(),True,False,self.identity()))
 def test_quarantine_identity_each(self):
  for k in REQUIRED_IDENTITY:
   with self.subTest(k=k):
    self.assertFalse(quarantine_gate(Engine(),True,True,{**self.identity(),k:False}))
    self.assertFalse(quarantine_gate(Engine(),True,True,{x:True for x in REQUIRED_IDENTITY if x!=k}))
 def test_no_delete_without_durable_copy(self):
  for k in ('gate','journal','encrypted','verified','flush','identity','safe_handle'):
   with self.subTest(k=k):self.assertEqual(transaction(**{k:False}),('blocked',False))
 def test_remove_failure(self):self.assertEqual(transaction(removed=False),('partial',True))
 def test_readback_failure(self):self.assertEqual(transaction(readback=False),('inconclusive',True))
 def test_success(self):self.assertEqual(transaction(),('isolated_verified',True))
 def test_heavy_conflict(self):
  for k in ('conflict','boot','one_click','severe'):
   with self.subTest(k=k):self.assertFalse(heavy_gate(**{k:True}))
 def test_heavy_manual(self):self.assertFalse(heavy_gate(manual=False))
 def test_heavy_authorized(self):self.assertFalse(heavy_gate(authorized=False))
 def test_heavy_ok(self):self.assertTrue(heavy_gate())
 def test_sfc_gate(self):
  self.assertEqual(repair_next(False),'blocked')
  self.assertEqual(repair_next(True,eligible=False),'blocked')
  self.assertEqual(repair_next(True),'sfc')
 def test_pkg_gate(self):
  keys=('verified_signed_manifest','official_origin','pinned_digest','supported_version','supported_rid','license_approval','sbom','secure_staging')
  self.assertTrue(package_gate(dict.fromkeys(keys,True)))
  for k in keys:
   with self.subTest(k=k):self.assertFalse(package_gate({x:True for x in keys if x!=k}))
if __name__=='__main__':unittest.main(verbosity=2)
