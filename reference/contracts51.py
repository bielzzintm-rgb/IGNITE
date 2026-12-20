"""Pure synthetic contract model — not Windows runtime, no IO or antivirus."""
from dataclasses import dataclass
@dataclass(frozen=True)
class Engine:
 package_verified: bool=True
 license_approved: bool=True
 rid_supported: bool=True
 supported_version: bool=True
 db_valid: bool=True
 db_age_hours: float=0
 defender_active: bool=False
def capability(e):
 if not all((e.package_verified,e.license_approved,e.rid_supported,e.supported_version,e.db_valid)):return 'blocked'
 if e.db_age_hours<0:return 'blocked'
 return 'limited' if e.db_age_hours>48 else 'ready'
def scan_status(code,*,completed=True,skipped=0,errors=0,truncated=False,correlated=True,achados=0):
 if not completed or truncated or not correlated or code not in (0,1,2):return 'inconclusive'
 if code==2 or errors or skipped:return 'partial' if achados else 'inconclusive'
 if code==1:return 'detections' if achados>0 else 'inconclusive'
 if achados:return 'inconclusive'
 return 'no_detections_in_scope'
REQUIRED_IDENTITY=('local_regular_file','authorized_scope','handle_identity','hash','not_active','no_protected_file','no_reparse','no_hardlink','no_ADS','no_UNC')
def quarantine_gate(engine, confirmed, consent, identity):
 return capability(engine)=='ready' and confirmed and consent and all(identity.get(k) is True for k in REQUIRED_IDENTITY)
def transaction(*,gate=True,journal=True,encrypted=True,verified=True,flush=True,identity=True,safe_handle=True,removed=True,readback=True):
 if not gate:return ('blocked',False)
 if not all((journal,encrypted,verified,flush,identity,safe_handle)):return ('blocked',False)
 if not removed:return ('partial',True)
 return ('isolated_verified' if readback else 'inconclusive',True)
def heavy_gate(*,manual=True,conflict=False,boot=False,one_click=False,severe=False,authorized=True):
 return manual and authorized and not any((conflict,boot,one_click,severe))
def repair_next(dism_verified, *,eligible=True):
 return 'sfc' if dism_verified and eligible else 'blocked'
def package_gate(manifest):
 return all(manifest.get(k) is True for k in ('verified_signed_manifest','official_origin','pinned_digest','supported_version','supported_rid','license_approval','sbom','secure_staging'))
