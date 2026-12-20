"""Rebuild catalog from immutable baselines; no OS operations."""
import json,csv,re,shutil
from pathlib import Path
R=Path(__file__).resolve().parents[1]; B=R/'baseline_4.0'/'catalog'; C=R/'catalog'; C.mkdir(exist_ok=True)
def read(p): return json.loads(p.read_text())
def write(n,v): (C/n).write_text(json.dumps(v,ensure_ascii=False,indent=2)+'\n')
def rows(p): return list(csv.DictReader(p.open()))
def csvwrite(n,rs):
 with (C/n).open('w',newline='') as f:
  w=csv.DictWriter(f,fieldnames=list(rs[0]));w.writeheader();w.writerows(rs)
for p in B.iterdir():
 if p.is_file():shutil.copyfile(p,C/p.name)
s=read(B/'sources.json')
doc=(R/'docs/02_SAUDE_REPARO_LIMPEZA.md').read_text()
for i,name,url in re.findall(r'^([0-9]+)\. ([^\n]+?): (https?://\S+)',doc,re.M):
 s[f'S{126+int(i)}']={'name':name,'url':url,'review':'curadoria preliminar; revalidar versão e cliente na integração'}
extras=[
('ClamAV releases','https://github.com/Cisco-Talos/clamav/releases'),
('ClamAV Windows FAQ','https://docs.clamav.net/faq/faq-win32.html'),
('ClamAV scan','https://docs.clamav.net/manual/Usage/Scanning.html'),
('ClamAV signatures/FreshClam','https://docs.clamav.net/manual/Usage/SignatureManagement.html'),
('ClamAV EOL','https://docs.clamav.net/faq/faq-eol.html'),
('ClamAV on-access Linux only','https://docs.clamav.net/manual/OnAccess.html'),
('ClamAV license and source','https://github.com/Cisco-Talos/clamav'),
('YARA-X CLI','https://virustotal.github.io/yara-x/docs/cli/commands/'),
('YARA-X releases/license','https://github.com/VirusTotal/yara-x'),
('MSERT','https://learn.microsoft.com/en-us/microsoft-365/security/intelligence/safety-scanner-download'),
('Microsoft DPAPI','https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata'),
('Microsoft file IDs','https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_info'),
('Microsoft job objects','https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects'),
('EICAR official','https://www.eicar.org/download-anti-malware-testfile/')]
for i,(n,u) in enumerate(extras,148):s[f'S{i}']={'name':n,'url':u,'review':'fonte oficial candidata; validar release, contrato e licença no repo/VM'}
write('sources.json',s)
ac=rows(B/'acceptance.csv')
for x in rows(R/'baseline_5.1_preliminar'/'acceptance51.csv'):
 criterion=x['criterion']
 if x['id']=='AC112':criterion='WSC identifica proteção residente; ClamAV independente e Defender opcional; não registrar IGNITE como AV'
 if x['id']=='AC113':criterion='Scan de cada motor autorizado, eventos correlacionados, escopo e diferença de efeito Defender/ClamAV'
 if x['id']=='AC116':criterion='EICAR oficial em VM isolada por motor; distinguir achado daquele scan de histórico antigo'
 if x['id']=='AC117':criterion='Defender remedia via mecanismo oficial autorizado; cofre próprio somente ClamAV; estado pós-ação, sem restaurar ameaça'
 if x['id']=='AC130':criterion='Build Release e upgrade 4.0→5.1 assinados, VM/hardware, logs e auditoria de código; todos gates aplicáveis'
 ac.append({'id':x['id'],'area':x['module'],'criterion':criterion,'status':'NOT_RUN','evidence':''})
more=[
('F27','ClamAV opera sem Defender; nenhum registro WSC falso ou desativação de proteção residente'),
('F27','Matriz SO/RID/política/AV terceiros/Windows modificado; N/D e motivo por provider'),
('F27','Sem alegação de realtime Windows; perfil prioritário IGNITE com escopo real, sem QuickScan nativo ClamAV'),
('F27','Manifesto assinado, origem oficial, RID, versão suportada, hash, licença e SBOM; rejeitar EOL/revogação'),
('F27','Staging rejeita zip-slip, reparse, ACL insegura, DLL hijack e TOCTOU; ativação atômica'),
('F27','FreshClam DB íntegra/autêntica, readback versão/data; DB ausente bloqueia, desatualizada scan limitado sem mutação'),
('F27','Parser distingue 0/1/2, inacessíveis, skips, limites, truncamento, cancelamento e inconclusivo'),
('F27','Runner isolado sem shell, rede/daemon no scan ou remoção automática; limites recursos e parâmetros tipados'),
('F27','Detecção vinculada scan ID, engine/DB, identidade, hash; duplicação/alteração invalidam achado'),
('F27','Cofre R2 por item; rejeita sistema, ativo, reparse, hardlink, UNC, ADS, identidade ou licença duvidosa'),
('F27','Cofre AES-GCM/DPAPI, nonce único, ACL, metadados mínimos sem upload ou execução'),
('F27','Cópia autenticada, hash/flush/journal antes de remover original por identidade; readback'),
('F27','Fault injection disco cheio/crash/reboot/race/corrupto, reconciliação idempotente sem nova mutação automática'),
('F27','Descarte irreversível consentido; nunca restaurar ameaça, nem cofre deletado silenciosamente'),
('F30','Inventário pós-infecção nativo, diferenças com evidência; somente restauração conhecida e CAS autorizada'),
('F30','Infecção ativa/grave bloqueia tuning/reparo imprudente; recomendar recuperação confiável e não prometer cura'),
('F27','YARA-X regras assinadas/licenciadas somente diagnóstico; MSERT opcional bloqueado sem licença, assinatura e preflight'),
('F28','SFC/DISM após avaliação de estado da ameaça; recheck não confunde reparo de integridade com cura de malware'),
('F30','Lock global e conflitos game/live/boot/Windows Update/drivers/app updater/servicing; nenhuma mutação em fila indevida'),
('F27','Atualização app, engine, DB separadas, consentimento, origem e rollback/indisponibilidade verificáveis'),
('F27','EICAR benigno oficial em VM descartável autorizada por motor; sem exclusões ou malware real'),
('F27','Teste real de ClamAV onde Defender legitimamente indisponível; sem forçar desinstalação/desativação para teste')]
for i,(area,criterion) in enumerate(more,131):ac.append(dict(id=f'AC{i}',area=area,criterion=criterion,status='NOT_RUN',evidence=''))
csvwrite('acceptance.csv',ac)
a=read(B/'actions.json')
def add(id,m,r,src,tests,desc,rollback='none'):
 a['actions'].append(dict(id=id,module=m,risk=r,mode='read_only' if r=='R0' else 'candidate',source_ids=[f'S{x}' for x in src],ac_ids=[f'AC{x}' for x in tests],rollback=rollback,description=desc,approved=False,automatic=False,prerequisites=['capability','scope','policy','resource_preflight','identity','consent_if_required','evidence'],verification='required'))
add('health.snapshot','F26','R0',[131,132],[111,112,128,129],'Inventário leve de saúde')
add('security.provider.inspect','F27','R0',[130,131,132],[112,131,132],'AV residente e status providers')
add('security.engine.inspect','F27','R0',[148,149,152],[132,134,136],'Inventário engine/DB')
for id,desc in [('install','Instalar engine oficial'),('update','Atualizar engine oficial')]:
 add('security.clamav.'+id,'F27','R2',[148,152,154],[134,135,150],' '+desc,'known_safe_version_if_available')
add('security.clamav.definitions.update','F27','R2',[151],[115,136,150],'Atualizar DB oficial FreshClam')
for id,desc in [('scoped','Áreas prioritárias IGNITE'),('full','Volumes locais elegíveis'),('custom','Escopo selecionado')]:
 add('security.clamav.scan.'+id,'F27','R0',[149,150,151,153],[113,114,116,131,133,136,137,138,139,151,152],desc+'; scan somente leitura, autorizado')
add('security.yarax.scan','F27','R0',[155,156],[147,138],'Indicadores complementares, optional gated')
add('security.msert.emergency','F27','R2',[157],[147,150],'Emergência opcional, bloqueado sem licença/API autorizadas')
add('security.defender.status','F27','R0',[127,130],[112,132],'Status Defender opcional')
add('security.defender.definitions.update','F27','R2',[127],[115,150],'Atualizar definições via provider')
for id in ['quick','full','custom']:
 add('security.defender.scan.'+id,'F27','R2',[127,128,133],[113,114,116,117,151],'Scan Defender, política pode remediar')
add('security.defender.scan.offline','F27','R2',[129],[118],'Offline, confirmação e reboot')
add('security.defender.history','F27','R0',[127,133],[116,117],'Histórico provider')
add('security.defender.remediate.active','F27','R2',[127,133],[117],'Remediação ativa por mecanismo suportado')
add('security.vault.inspect','F27','R0',[158,159],[139,141,144],'Metadados do cofre')
add('security.vault.isolate','F27','R2',[150,158,159],[136,139,140,141,142,143],'Isolar arquivo elegível confirmado; sem ação automática')
add('security.vault.purge','F27','R2',[158],[144],'Descartar item do cofre, irreversível')
add('repair.persistence.inspect','F30','R0',[146,147],[145,146],'Inventário pós-infecção; sem mutações')
add('repair.sfc.verify','F28','R0',[136,140],[119,121],'SFC verifyonly')
add('repair.dism.check','F28','R0',[138,139],[119,121],'DISM CheckHealth')
add('repair.dism.scan','F28','R0',[138,139],[119,121],'DISM ScanHealth')
add('repair.dism.restore','F28','R2',[137,138,139],[120,121,148],'DISM RestoreHealth, consentimento')
add('repair.sfc.repair','F28','R2',[136,137,140],[120,121,148],'SFC scannow após DISM verificado')
add('storage.health','F29','R0',[145,146],[122],'Saúde física; N/D quando ausente')
add('storage.disk.scan','F29','R2',[142],[123],'CHKDSK /scan NTFS elegível')
add('storage.disk.repair','F29','R2',[142],[123],'Correção específica suportada, confirmação')
add('storage.component.analyze','F29','R0',[141],[125],'DISM AnalyzeComponentStore')
add('storage.component.cleanup','F29','R2',[141],[125],'DISM StartComponentCleanup sem ResetBase')
add('health.jobs.inspect','F30','R0',[160],[126,127,149],'Journal e fila')
add('health.postinfection.preview','F30','R0',[136,138],[145,146,148],'Plano de recuperação baseado em evidência')
a['status']='specification_only';write('actions.json',a)
n=read(B/'navigation.json');n['version']='5.1'
n['primary'].insert(-1,{'title':'Saúde do PC','modules':['F26','F27','F28','F29','F30']})
n['regions'][-1]['areas'].insert(-1,'Saúde do PC')
n['quick_actions'].append('Analisar saúde')
n['health_children']=['Visão geral','Segurança','Reparação','Limpeza','Diagnóstico']
n['security_children']=['Motores','Verificação','Detecções','Quarentena','Definições','Recuperação pós-infecção']
n['icons']['Saúde do PC']='shield-check'
write('navigation.json',n)
bp=read(B/'background_policy.json');bp['never_reapply']+= [x['id'] for x in a['actions'][59:]]
write('background_policy.json',bp)
f=read(B/'flow_contract.json');f['version']=2;f['states']+=['failed','inconclusive','cancel_requested','awaiting_uac'];f['rules']+=['health jobs require global heavy lock','no maintenance mutation or scan in one-click/boot','no false clean verdict','quarantine separate R2 consent','Defender optional; no protection disable'];write('flow_contract.json',f)
policy=dict(version='5.1',mandatory_engine='ClamAV',provider_independent_of_defender=True,defender_optional=True,windows_realtime_claim=False,register_wsc=False,disable_resident_protection=False,auto_remediate=False,auto_run_boot=False,scan_upload=False,stale_db_hours=48,missing_invalid_db='blocked',stale_valid_db='warning_read_only_scan_no_quarantine',engine_package_required=['verified_signed_manifest','official_origin','pinned_digest','supported_version','supported_rid','license_approval','sbom','secure_staging'],scan_forbidden=['--remove','--move','--copy','shell','daemon','network','arbitrary_arguments'],yarax='optional_read_only_gated',msert='optional_license_gated_not_bundled')
write('security_provider_policy.json',policy)
write('quarantine_policy.json',dict(version='5.1',engine='ClamAV',risk='R2',auto=False,restore_malware=False,require=['fresh_valid_db','confirmed_detection','per_item_consent','local_regular_file','authorized_scope','handle_identity','hash','not_active','no_protected_file','no_reparse','no_hardlink','no_ADS','no_UNC','durable_journal','encrypted_verified_copy','flush','revalidate_identity','safe_handle_removal','readback'],failure='partial_or_blocked_no_automatic_delete',cryptography='AES-GCM with unique nonce + DPAPI key + ACL',purge='R2_explicit_irreversible'))
write('maintenance_policy.json',dict(heavy_lock='machine_global',auto_boot=False,auto_one_click=False,block_on=['game','live','servicing','pending_reboot','low_space','thermals','physical_disk_failure','active_severe_infection','managed_policy_conflict'],repair_order=['preflight','DISM RestoreHealth','verify DISM','SFC scannow','recheck'],reuse=['storage.preview','storage.temp.confirmed','diagnostics.events'],prohibit=['ResetBase','forced_dismount','disable_security','kill_servicing','arbitrary_shell','manual_WinSxS_deletion'],progress='measured_or_indeterminate'))
write('engine_manifest_example.json',dict(status='INVALID_EXAMPLE_NOT_FOR_INSTALL',engine='ClamAV',version=None,rid=None,official_url=None,sha256=None,signature=None,key_id=None,sbom=None,license_approval=None,expires=None))
cl=rows(B/'release_closure.csv')
for scope,required in [('AC111-130 health','Windows integration, EICAR, SFC/DISM/SSD, regression'),('AC131-138 engine','real packages, signed manifest, license, VM provider matrix'),('AC139-144 vault','review code, identity, fault injection, real isolated VM'),('AC145-152 recovery','native evidence, queue, updates, EICAR, Windows matrix')]:
 cl.append(dict(scope=scope,status='BLOCKED',required=required))
csvwrite('release_closure.csv',cl)
h=[]
for env in ['Win11 x64 supported clean','Win11 x64 legitimate Defender unavailable','Win11 x64 third-party AV','Win11 ARM64 only supported native packages','Windows managed policy','Windows 10 supported ESU if applicable','pt-BR/en-US user and UAC cancelled','offline/stale/invalid DB','upgrade signed 4.0 to 5.1','VM disk-full/reboot/race','physical SSD/HDD/RAID','gaming+TikTok LIVE Studio']:
 h.append(dict(environment=env,status='NOT_RUN',evidence='',required='record exact OS/build/RID/provider/version/source; scope AC and result'))
csvwrite('security_homologation.csv',h)
names=['01_saude_visao_geral','02_motores_seguranca','03_scan','04_deteccoes','05_revisar_quarentena','06_cofre','07_reparacao','08_limpeza','09_diagnostico_ssd','10_recuperacao_pos_infeccao','11_definicoes','12_inicio_51']
write('visual_manifest.json',dict(version='5.1',prototype_only=True,individual=[x+'.png' for x in names],atlas='00_atlas.png',inherited='baseline_4.0/assets/00_atlas.png',history='baseline_5.1_preliminar/assets'))
print(len(a['actions']),len(ac),len(s))
