"""Pure synthetic 4.0 gates, not Windows code nor a signature verifier.
A production C# broker must obtain every bit from independently verified evidence.
"""
from dataclasses import dataclass
from datetime import datetime, timezone
from urllib.parse import urlsplit
import re
from math import ceil,isfinite
def can_reapply(action, policy, evidence):
    return (action in policy['reapply_allowed'] and action not in policy['never_reapply']
        and all(evidence.get(key) is True for key in policy['require']))
def gpu_allowed(policy, capability):
    return all(capability.get(k) is True for k in policy['require']) and capability.get('operation') in policy['approved_operations'] and capability.get('operation') in ('official_gpu_preset','official_gpu_auto') and not any(capability.get(k) for k in ('on_boot','one_click','cpu','manual','firmware'))
def install_driver(e, policy):
    return 'drivers.update.selected' in policy['approved_install_actions'] and all(e.get(k) is True for k in ('present','offer_exact','policy','signed','homologated','consent','journal','no_game_live','one_item')) and not any(e.get(k) for k in ('firmware','force','boot_critical','ambiguous','auto_install'))
def frames(intervals):
    if len(intervals)<2 or any(not isfinite(x) or x<=0 for x in intervals):return None
    a=sorted(intervals);n=len(a)
    return {'fps':1000*n/sum(a),'p99':a[ceil(n*.99)-1],'one_percent_low':1000/(sum(a[-ceil(n*.01):])/ceil(n*.01)),'preliminary':n<1000}
def semver_stable(v):
    if type(v) is not str or not re.fullmatch(r'(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)',v):return None
    return tuple(map(int,v.split('.')))
def manifest_gate(m, current, now, verification, policy):
    # fixture uses explicit booleans for independent signature/hash/publisher verification; no actual crypto in this example
    if not policy.get('configured') or not policy.get('pinned_manifest_key') or not all(verification.get(k) is True for k in ('detached_signature','asset_hash_size','authenticode','publisher_match','elevated_recheck','consent','homologated_vm','no_game_live')):return False
    if not set(policy['manifest_required'])<=m.keys() or m.get('example_only') or m['schema']!=1:return False
    v,cv=semver_stable(m['version']),semver_stable(current['version'])
    if v is None or cv is None or v<=cv:return False
    if type(m['sequence']) is not int or m['sequence']<=current['sequence'] or m['channel']!=current['channel'] or m['rid']!=current['rid']:return False
    if type(m['min_os_build']) is not int or m['min_os_build']>current['os_build']:return False
    if type(m['asset_size']) is not int or m['asset_size']<=0 or not isinstance(m['asset_sha256'],str) or not re.fullmatch('[0-9a-f]{64}',m['asset_sha256']):return False
    try:
        issue=datetime.fromisoformat(m['issued_utc']); expiry=datetime.fromisoformat(m['expires_utc'])
        if not issue<=now<expiry:return False
        p=urlsplit(m['asset_url'])
        if p.scheme!='https' or p.username or p.password or p.hostname not in policy['allowed_hosts'] or p.port not in (None,443):return False
    except (ValueError,TypeError,KeyError):return False
    return m['asset_name']=='IGNITE_Setup_x64.exe' and m['publisher_policy']==current['publisher_policy']
