"""Synthetic contract model only. No OS, DNS, network or process operations."""
from statistics import median
from math import ceil,isfinite
def measure(values):
 if len(values)<12 or any(x is not None and (not isfinite(x) or x<0) for x in values):return None
 valid=sorted(x for x in values if x is not None)
 rate=len(valid)/len(values)
 if rate<.95:return None
 return {'rate':rate,'median':median(valid),'p95':valid[ceil(.95*len(valid))-1]}
def dns_pair(a,b,same_profile=True,same_family=True,same_transport=True,route_verified=True):
 if not all((same_profile,same_family,same_transport,route_verified)):return None
 a,b=measure(a),measure(b)
 if not a or not b:return None
 return (max(a['p95'],b['p95']),max(a['median'],b['median']))
def dns_gate(*,identity=True,mode=True,policy=True,consent=True,route=True,restorable=True,conflict=False,family=True,manual=True):
 return all((identity,mode,policy,consent,route,restorable,family,manual)) and not conflict
def restore(*,same_identity,expected_current,original_known):
 return 'restore' if same_identity and expected_current and original_known else 'blocked'
def game_gate(*,identity=True,same_sid=True,compatible=True,consent=True,protected=False,priority='AboveNormal',baseline=True,external_change=False):
 return all((identity,same_sid,compatible,consent,baseline)) and not (protected or external_change) and priority in ['Normal','AboveNormal']
