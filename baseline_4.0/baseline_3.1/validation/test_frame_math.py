"""Independent synthetic reference checks; not C# runtime tests or game benchmark."""
import math, unittest

def metrics(xs):
    if not 1 <= len(xs) <= 10_000_000 or any(not math.isfinite(x) or x <= 0 for x in xs):
        raise ValueError('invalid interval')
    a=sorted(xs); n=len(a); total=sum(a); fps=1000*n/total
    if not math.isfinite(total) or not math.isfinite(fps) or fps<=0: raise ValueError('invalid aggregate')
    low=None
    if n>=100:
        k=math.ceil(n*.01); low=1000/(sum(a[-k:])/k)
        if not math.isfinite(low) or low<=0: raise ValueError('invalid tail')
    return fps,a[math.ceil(n*.95)-1],a[math.ceil(n*.99)-1],low

class FrameMath(unittest.TestCase):
    def test_constant(self): self.assertEqual(metrics([10.]*100),(100.,10.,10.,100.))
    def test_stutter(self):
        fps,p95,p99,low=metrics([10.]*99+[100.]); self.assertAlmostEqual(fps,100000/1090); self.assertEqual((p95,p99,low),(10.,10.,10.))
    def test_weighted(self): self.assertEqual(metrics([5.,15.]),(100.,15.,15.,None))
    def test_order(self): self.assertEqual(metrics([5.,15.,10.]),metrics([10.,5.,15.]))
    def test_invalid(self):
        for xs in ([],[0.],[-1.],[float('nan')],[float('inf')],[sys_float_max,sys_float_max]):
            with self.subTest(xs=xs), self.assertRaises(ValueError): metrics(xs)
    def test_tail_size(self):
        self.assertEqual(metrics([10.]*99)[3],None); self.assertAlmostEqual(metrics([10.]*99+[20.,40.])[3],1000/30)
    def test_reported_fps_loss(self):
        self.assertAlmostEqual((180-80)/180*100,55.5555555556); self.assertAlmostEqual((180-70)/180*100,61.1111111111)
sys_float_max=float.fromhex('0x1.fffffffffffffp+1023')
if __name__=='__main__': unittest.main(verbosity=2)
