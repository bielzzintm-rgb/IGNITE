from pathlib import Path
import sys,unittest,json
from datetime import datetime, timezone
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'reference'))
from contracts_v4 import *
C=Path(__file__).resolve().parents[1]/'catalog'
def load(n):return json.loads((C/n).read_text())
class GateTests(unittest.TestCase):
    def setUp(self):
        self.b=load('background_policy.json');self.g=load('tuning_policy.json');self.u=load('update_policy.json');self.d=load('driver_policy.json')
        self.bg={k:True for k in self.b['require']};self.gpu={k:True for k in self.g['require']};self.gpu['operation']='official_gpu_auto'
        self.dr={k:True for k in ('present','offer_exact','policy','signed','homologated','consent','journal','no_game_live','one_item')}
        self.m={'schema':1,'version':'4.0.1','sequence':2,'channel':'stable','rid':'win-x64','min_os_build':19044,'issued_utc':'2026-01-01T00:00:00+00:00','expires_utc':'2027-01-01T00:00:00+00:00','asset_name':'IGNITE_Setup_x64.exe','asset_size':100,'asset_sha256':'a'*64,'asset_url':'https://example.invalid/asset','publisher_policy':'fixture'}
        self.cur={'version':'4.0.0','sequence':1,'channel':'stable','rid':'win-x64','os_build':26300,'publisher_policy':'fixture'}
        self.ver={k:True for k in ('detached_signature','asset_hash_size','authenticode','publisher_match','elevated_recheck','consent','homologated_vm','no_game_live')};self.now=datetime(2026,12,18,tzinfo=timezone.utc)
    def check(self):return manifest_gate(self.m,self.cur,self.now,self.ver,self.u)
    def config(self):self.u.update(configured=True,pinned_manifest_key='fixture-only',allowed_hosts=['example.invalid'])
    def test_reapply_eligible(self):self.assertTrue(can_reapply('power.plan.switch',self.b,self.bg))
    def test_reapply_block_gpu(self):self.assertFalse(can_reapply('gpu.vendor.tuning.auto',self.b,self.bg))
    def test_reapply_block_driver(self):self.assertFalse(can_reapply('drivers.update.selected',self.b,self.bg))
    def test_reapply_conflict(self):self.bg['no_conflict']=False;self.assertFalse(can_reapply('power.plan.switch',self.b,self.bg))
    def test_reapply_missing_consent(self):self.bg.pop('consent');self.assertFalse(can_reapply('power.plan.switch',self.b,self.bg))
    def test_tuning_unapproved(self):self.assertFalse(gpu_allowed(self.g,self.gpu))
    def test_tuning_candidate_gate_fixture(self):self.g['approved_operations']=['official_gpu_auto'];self.assertTrue(gpu_allowed(self.g,self.gpu))
    def test_tuning_cpu(self):self.g['approved_operations']=['official_gpu_auto'];self.gpu['cpu']=True;self.assertFalse(gpu_allowed(self.g,self.gpu))
    def test_tuning_boot(self):self.g['approved_operations']=['official_gpu_auto'];self.gpu['on_boot']=True;self.assertFalse(gpu_allowed(self.g,self.gpu))
    def test_tuning_limits_missing(self):self.g['approved_operations']=['official_gpu_auto'];self.gpu['limits_known']=False;self.assertFalse(gpu_allowed(self.g,self.gpu))
    def test_tuning_driver_mismatch(self):self.g['approved_operations']=['official_gpu_auto'];self.gpu['device_driver_os_match']=False;self.assertFalse(gpu_allowed(self.g,self.gpu))
    def test_driver_unapproved(self):self.assertFalse(install_driver(self.dr,self.d))
    def test_driver_fixture(self):self.d['approved_install_actions']=['drivers.update.selected'];self.assertTrue(install_driver(self.dr,self.d))
    def test_driver_ambiguous(self):self.d['approved_install_actions']=['drivers.update.selected'];self.dr['ambiguous']=True;self.assertFalse(install_driver(self.dr,self.d))
    def test_driver_unsigned(self):self.d['approved_install_actions']=['drivers.update.selected'];self.dr['signed']=False;self.assertFalse(install_driver(self.dr,self.d))
    def test_driver_during_game(self):self.d['approved_install_actions']=['drivers.update.selected'];self.dr['no_game_live']=False;self.assertFalse(install_driver(self.dr,self.d))
    def test_driver_auto(self):self.d['approved_install_actions']=['drivers.update.selected'];self.dr['auto_install']=True;self.assertFalse(install_driver(self.dr,self.d))
    def test_frames_constant(self):self.assertAlmostEqual(frames([10]*1000)['fps'],100);self.assertEqual(frames([10]*1000)['one_percent_low'],100)
    def test_frames_bad(self):self.assertIsNone(frames([0,10]));self.assertIsNone(frames([float('nan'),10]))
    def test_frames_low(self):self.assertAlmostEqual(frames([10]*990+[20]*10)['one_percent_low'],50)
    def test_frames_preliminary(self):self.assertTrue(frames([10,10])['preliminary'])
    def test_manifest_unconfigured(self):self.assertFalse(self.check())
    def test_manifest_fixture_valid(self):self.config();self.assertTrue(self.check())
    def test_manifest_no_sig(self):self.config();self.ver['detached_signature']=False;self.assertFalse(self.check())
    def test_manifest_wrong_pub(self):self.config();self.ver['publisher_match']=False;self.assertFalse(self.check())
    def test_manifest_hash(self):self.config();self.ver['asset_hash_size']=False;self.assertFalse(self.check())
    def test_manifest_replay(self):self.config();self.m['sequence']=1;self.assertFalse(self.check())
    def test_manifest_downgrade(self):self.config();self.m['version']='3.1.0';self.assertFalse(self.check())
    def test_manifest_expired(self):self.config();self.m['expires_utc']='2026-02-01T00:00:00+00:00';self.assertFalse(self.check())
    def test_manifest_rid(self):self.config();self.m['rid']='win-arm64';self.assertFalse(self.check())
    def test_manifest_url(self):self.config();self.m['asset_url']='https://evil.invalid/setup.exe';self.assertFalse(self.check())
    def test_manifest_channel(self):self.config();self.m['channel']='beta';self.assertFalse(self.check())
    def test_manifest_live(self):self.config();self.ver['no_game_live']=False;self.assertFalse(self.check())
    def test_manifest_sample(self):self.config();self.m=load('update_manifest_example.json');self.assertFalse(self.check())
if __name__=='__main__':unittest.main(verbosity=2)
