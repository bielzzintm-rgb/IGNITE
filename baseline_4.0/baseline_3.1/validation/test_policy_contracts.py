"""Pure synthetic contract examples, NOT Windows/provider/product tests."""
import json,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
def load(n):return json.loads((ROOT/'catalog'/n).read_text())
def topology(rows):
    keys=[(group,index) for group,index,_ in rows]
    if len(keys)!=len(set(keys)): raise ValueError('duplicate CPU set identity')
    if any(x not in (True,False,None) for _,_,x in rows):raise ValueError('invalid parked value')
    return dict(parked=sum(x is True for _,_,x in rows),unparked=sum(x is False for _,_,x in rows),unknown=sum(x is None for _,_,x in rows))
def driver_offer(online,offers,verified,managed=False):
    if managed:return 'managed'
    if not online:return 'offline'
    if not offers:return 'no_offer_from_current_source'
    if len(offers)!=1 or not verified:return 'ambiguous'
    return 'offer_available'
def flow_progress(done,total,terminal=False):
    if total is None:return None
    if total<=0 or not 0<=done<=total:raise ValueError('invalid units')
    return min(100 if terminal else 99,100*done//total)
class Contracts(unittest.TestCase):
    def test_cpu_group_identity(self):
        self.assertEqual(topology([(0,0,True),(1,0,False),(0,1,None)]),dict(parked=1,unparked=1,unknown=1))
    def test_cpu_duplicate_rejected(self):
        with self.assertRaises(ValueError):topology([(0,0,True),(0,0,False)])
    def test_missing_provider_is_not_unparked(self):
        self.assertEqual(topology([(0,0,None)])['unparked'],0)
    def test_driver_no_offer(self):
        self.assertIn(driver_offer(True,[],False),load('driver_policy.json')['status'])
        self.assertEqual(driver_offer(True,[],False),'no_offer_from_current_source')
    def test_driver_ambiguous(self):
        self.assertEqual(driver_offer(True,[1,2],True),'ambiguous')
        self.assertEqual(driver_offer(True,[1],False),'ambiguous')
    def test_driver_offline_or_managed(self):
        self.assertEqual(driver_offer(False,[1],True),'offline')
        self.assertEqual(driver_offer(True,[1],True,True),'managed')
    def test_driver_policy_no_install(self):
        self.assertFalse(load('driver_policy.json')['approved_install_actions'])
    def test_tuning_read_only(self):
        for a in load('actions.json')['actions']:
            if a['module']=='F20':self.assertEqual(a['mode'],'read_only')
    def test_no_automatic_approval(self):
        self.assertTrue(all(not a['approved'] and not a['automatic'] for a in load('actions.json')['actions']))
    def test_flow_no_fake_completion(self):
        self.assertIsNone(flow_progress(0,None));self.assertEqual(flow_progress(2,5),40);self.assertEqual(flow_progress(5,5),99);self.assertEqual(flow_progress(5,5,True),100)
        with self.assertRaises(ValueError):flow_progress(6,5)
    def test_driver_tuning_excluded(self):
        self.assertIn('no drivers/tuning in one-click cycle',load('flow_contract.json')['rules'])
    def test_debloat_policy(self):
        self.assertEqual(load('debloat_categories.json')['default'],'preview_only')
        self.assertEqual(load('registry_policy.json')['approved_write_keys'],[])
if __name__=='__main__':unittest.main(verbosity=2)
