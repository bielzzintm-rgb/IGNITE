"""Synthetic Python examples of 3.1 contracts; not execution of the C# reference."""
import unittest
def driver(present,valid,problem,code):
    if present is False: return 'not_present'
    if present is not True or not valid or problem is None: return 'unknown'
    if not problem: return 'no_problem_reported'
    if code==28:return 'missing_driver'
    if code==1:return 'not_configured'
    if code in (0,None):return 'unknown'
    return 'device_problem'
def processes(before,after):
    ids=[x[0] for x in after]
    if len(ids)!=len(set(ids)):raise ValueError('duplicate')
    active=idle=unknown=0
    for pid,start,cpu in after:
        old=[(s,c) for p,s,c in before if p==pid]
        if len(old)!=1 or start is None or cpu is None or old[0][0]!=start or old[0][1] is None or cpu<old[0][1]:unknown+=1
        elif cpu>old[0][1]:active+=1
        else:idle+=1
    return len(after),active,idle,unknown
def select(items,exclude):
    if len({x[0] for x in items})!=len(items):raise ValueError('duplicate')
    return sorted(name for name,eligible,protected,scope in items if eligible and not protected and scope and name not in exclude)
def removal(protected,managed,official,modify):
    if protected:return 'protected'
    if managed:return 'managed'
    if official is True:return 'removable'
    if official is False and modify is True:return 'modify_only'
    return 'unknown'
def max_preview(**caps):
    required={'ac','oem','homologated','limits','no_conflict','min100','max100','epp0','journal'}
    if set(caps)!=required or not all(caps.values()):return None
    return {'PROCTHROTTLEMIN':100,'PROCTHROTTLEMAX':100,'PERFEPP':0}
class Cases(unittest.TestCase):
    def test_missing(self):self.assertEqual(driver(True,True,True,28),'missing_driver')
    def test_code_one(self):self.assertEqual(driver(True,True,True,1),'not_configured')
    def test_disabled(self):self.assertEqual(driver(True,True,True,22),'device_problem')
    def test_bad_status(self):self.assertEqual(driver(True,False,True,28),'unknown')
    def test_disconnected(self):self.assertEqual(driver(False,True,True,28),'not_present')
    def test_no_problem_flag(self):self.assertEqual(driver(True,True,False,28),'no_problem_reported')
    def test_missing_status(self):self.assertEqual(driver(True,True,None,28),'unknown')
    def test_unknown_problem(self):self.assertEqual(driver(True,True,True,None),'unknown')
    def test_process_window(self):self.assertEqual(processes([(1,1,3),(2,2,2),(3,3,10)],[(1,1,5),(2,2,2),(3,4,11),(4,None,None)]),(4,1,1,2))
    def test_process_duplicate(self):
        with self.assertRaises(ValueError):processes([],[(1,1,1),(1,1,1)])
    def test_cpu_counter_reset(self):self.assertEqual(processes([(1,1,3)],[(1,1,2)]),(1,0,0,1))
    def test_selection(self):self.assertEqual(select([('good',1,0,1),('protected',1,1,1),('excluded',1,0,1),('scope',1,0,0),('unknown',0,0,1)],{'excluded'}),['good'])
    def test_selection_duplicate(self):
        with self.assertRaises(ValueError):select([('a',1,0,1),('a',1,0,1)],set())
    def test_remove_protected(self):self.assertEqual(removal(True,False,True,True),'protected')
    def test_remove_managed(self):self.assertEqual(removal(False,True,True,True),'managed')
    def test_remove_modify_only(self):self.assertEqual(removal(False,False,False,True),'modify_only')
    def test_remove_unknown(self):self.assertEqual(removal(False,False,None,True),'unknown')
    def test_remove_official(self):self.assertEqual(removal(False,False,True,False),'removable')
    def test_max_profile_all_gates(self):
        c={k:True for k in ('ac','oem','homologated','limits','no_conflict','min100','max100','epp0','journal')}
        self.assertEqual(max_preview(**c),{'PROCTHROTTLEMIN':100,'PROCTHROTTLEMAX':100,'PERFEPP':0})
        for k in c:
            with self.subTest(gate=k):self.assertIsNone(max_preview(**(c|{k:False})))
if __name__=='__main__':unittest.main(verbosity=2)
