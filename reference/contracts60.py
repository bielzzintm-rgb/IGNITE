"""Synthetic normative contracts; not operating-system implementation or actual security checks."""
from dataclasses import dataclass
@dataclass(frozen=True)
class Service:
 id:str
 start:str
 desired:str
 native:bool=True
 known:bool=True
 allowed:bool=True
 homologated:bool=True
 dependency_safe:bool=True
 feature_unused:bool=True
 policy_ok:bool=True
 active:bool=False
 @property
 def eligible(self):
  return (all([self.native,self.known,self.allowed,self.homologated,self.dependency_safe,self.feature_unused,self.policy_ok])
   and not self.active and self.start!=self.desired and self.start!='Disabled' and self.desired in ('Manual','Disabled'))
def selection(rows,previous=(),excluded=(),select_all=False,visible=None):
 ids={r.id for r in rows if r.eligible}
 scope=ids if visible is None else ids&set(visible)
 out=(set(previous)&ids)|(scope if select_all else set())
 return out-set(excluded)
def toggle(rows,selected,id,checked):
 ids={r.id for r in rows if r.eligible}
 if id not in ids:return set(selected)&ids
 return ((set(selected)|{id}) if checked else (set(selected)-{id}))&ids
def apply_service(r,selected,consent,plan_generation,observed_generation,r2_consent=False):
 return bool(r.eligible and r.id in selected and consent and plan_generation==observed_generation and (r.desired!='Disabled' or r2_consent))
def restore_if_equal(current,applied,original):
 return original if current==applied else None
def provider_for_scan(*,requested='default',explicit=False,feed_configured=False,feed_valid=False,wua_available=False):
 if requested=='wua':
  return 'WUA' if explicit and wua_available else 'blocked'
 if requested=='local':return 'local_import' if explicit else 'blocked'
 if requested=='default':return 'ignite_catalog' if feed_configured and feed_valid else 'catalog_unavailable'
 return 'blocked'
def boost_candidate(*,supported,policy,thermal,consent,homologated,ac,frequency_request=None):
 return bool(all([supported,policy,thermal,consent,homologated,ac]) and frequency_request is None)
def hibernate_gate(*,supported,restore_known,consent,policy,homologated,automatic=False):
 return all([supported,restore_known,consent,policy,homologated,not automatic])
def svchost_write_allowed(*,production=True):
 return False # no write action in catalog; laboratory study outside released product
def honest_progress(done,total,verified,terminal):
 if total is None or total<=0:return None
 if not 0<=verified<=done<=total:return None
 return 100*done/total if done<total or terminal else None
def viewport_mode(width_dip):
 return 'expanded' if width_dip>=1200 else 'compact' if width_dip>=960 else 'stacked'
