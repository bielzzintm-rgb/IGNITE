"""Pure synthetic contracts; not Windows implementations or security validators."""
from dataclasses import dataclass
from urllib.parse import urlsplit
def cpu_delta(prev,cur):
 if prev is None or cur is None:return None
 # (idle,kernel,user), kernel includes idle
 d=[b-a for a,b in zip(prev,cur)]; total=d[1]+d[2]
 if min(d)<0 or total<=0 or d[0]>total:return None
 return 100*(total-d[0])/total
def disk_active(idle):
 return 100-idle if idle is not None and 0<=idle<=100 else None
def storage_used(total,free):
 return 100*(total-free)/total if total>0 and 0<=free<=total else None
def gpu_busy(engines):
 if not engines or any(v<0 or v>100 for v in engines.values()):return None
 return max(engines.values())
def publish(last_seq,new_seq,age_ms):
 return new_seq>last_seq and 0<=age_ms<=3000
def compose_power(oem,existing,energy,parking,*,ac,cap,consent,homologated,sensor,conflict=False):
 if not all([ac,cap,consent,homologated,sensor]) or conflict:return None
 out=dict(oem if existing is None else existing)
 if energy=='maximum':out.update(min_ac=100,max_ac=100,epp_ac=0)
 elif energy=='adaptive':out.update(min_ac=oem['min_ac'],max_ac=100,epp_ac=oem['epp_ac'])
 elif energy is not None:return None
 if parking is not None:out['park_ac']=parking
 return out
def restore_cas(current,applied,previous):
 return previous if current==applied else None
def feed_gate(*,configured,signature,expiry,sequence,last_sequence,revoked=False):
 return all([configured,signature,expiry,sequence>last_sequence,not revoked])
def driver_gate(*,source,wua_usable=False,identity=True,trust=True,hash_ok=True,rank=True,policy=True,backup=True,consent=True,homologated=True,critical=False,playing=False,targets_equal=True,feed_valid=False,import_verified=False,url='https://vendor.example/p',allowed_hosts=('vendor.example',)):
 if source=='wua': origin=wua_usable
 elif source=='curated':
  u=urlsplit(url);origin=feed_valid and u.scheme=='https' and u.hostname in allowed_hosts and not u.username and not u.password and u.port in (None,443)
 elif source=='local':origin=import_verified
 else:origin=False
 return bool(origin and all([identity,trust,hash_ok,rank,policy,backup,consent,homologated,targets_equal]) and not critical and not playing)
def verify_install(*,exit_ok,expected,observed,healthy,reboot):
 if reboot:return 'restart_required'
 if exit_ok and expected==observed and healthy:return 'verified'
 return 'not_verified'
def driver_rollback(*,backup,identity,consent,conflict=False):
 return all([backup,identity,consent,not conflict])
