from pathlib import Path
import sys,unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'reference'))
from contracts_rede_jogos import *
class TestContracts(unittest.TestCase):
 def test_median(self):self.assertEqual(measure(list(range(1,13)))['median'],6.5)
 def test_p95(self):self.assertEqual(measure(list(range(1,13)))['p95'],12)
 def test_insufficient(self):self.assertIsNone(measure([1]*11))
 def test_timeout(self):self.assertIsNone(measure([1]*11+[None]))
 def test_valid_95(self):self.assertEqual(measure([1]*19+[None])['rate'],.95)
 def test_nan(self):self.assertIsNone(measure([1]*11+[float('nan')]))
 def test_negative(self):self.assertIsNone(measure([1]*11+[-1]))
 def test_pair_valid(self):self.assertEqual(dns_pair([3]*12,[4]*12),(4,4))
 def test_pair_bad_secondary(self):self.assertIsNone(dns_pair([3]*12,[None]*12))
 def test_pair_identity(self):
  for k in ('same_profile','same_family','same_transport','route_verified'):self.assertIsNone(dns_pair([3]*12,[4]*12,**{k:False}))
 def test_dns_default(self):self.assertTrue(dns_gate())
 def test_dns_gates(self):
  for k in ('identity','mode','policy','consent','route','restorable','family','manual'):self.assertFalse(dns_gate(**{k:False}))
 def test_dns_conflict(self):self.assertFalse(dns_gate(conflict=True))
 def test_restore(self):self.assertEqual(restore(same_identity=True,expected_current=True,original_known=True),'restore')
 def test_restore_changed(self):self.assertEqual(restore(same_identity=True,expected_current=False,original_known=True),'blocked')
 def test_restore_reused(self):self.assertEqual(restore(same_identity=False,expected_current=True,original_known=True),'blocked')
 def test_restore_unknown(self):self.assertEqual(restore(same_identity=True,expected_current=True,original_known=False),'blocked')
 def test_game_ok(self):self.assertTrue(game_gate())
 def test_game_protected(self):self.assertFalse(game_gate(protected=True))
 def test_game_priorities(self):
  for p in ('High','Realtime','Idle','Unknown'):self.assertFalse(game_gate(priority=p))
 def test_game_gates(self):
  for k in ('identity','same_sid','compatible','consent','baseline'):self.assertFalse(game_gate(**{k:False}))
 def test_game_external(self):self.assertFalse(game_gate(external_change=True))
if __name__=='__main__':unittest.main(verbosity=2)
