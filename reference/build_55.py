"""Extends immutable 5.1.1 catalog; no live Windows actions."""
import json,csv
from pathlib import Path
R=Path(__file__).resolve().parents[1]; C=R/'catalog'; B=R/'baseline_5.1.1_delta/catalog'
def read(n):return json.loads((B/n).read_text())
def write(n,d):(C/n).write_text(json.dumps(d,ensure_ascii=False,indent=2)+'\n')
def csvread(n):return list(csv.DictReader((B/n).open()))
def csvwrite(n,data):
 with (C/n).open('w',newline='') as f:
  w=csv.DictWriter(f,fieldnames=list(data[0]));w.writeheader();w.writerows(data)
src=read('sources.json')
newsrc=[
('PowrProf — duplicar plano','https://learn.microsoft.com/en-us/windows/win32/api/powersetting/nf-powersetting-powerduplicatescheme'),
('PowrProf — escrever índice CA','https://learn.microsoft.com/en-us/windows/win32/api/powrprof/nf-powrprof-powerwriteacvalueindex'),
('CPU mínimo','https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-minperformance'),
('CPU máximo','https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-maxperformance'),
('EPP','https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfenergypreference'),
('Boost mode','https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfboostmode'),
('AMD SDK monitoramento: leitura','https://www.amd.com/en/developer/ryzen-master-monitoring-sdk.html'),
('PnPUtil sintaxe','https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/pnputil-command-syntax'),
('DiInstallDriver','https://learn.microsoft.com/en-us/windows/win32/api/newdev/nf-newdev-diinstalldriverw'),
('Ranking Windows','https://learn.microsoft.com/en-us/windows-hardware/drivers/install/how-windows-selects-drivers'),
('Catálogo de assinatura de driver','https://learn.microsoft.com/en-us/windows-hardware/drivers/install/catalog-files'),
('Assinatura driver','https://learn.microsoft.com/en-us/windows-hardware/drivers/install/driver-signing'),
('SetupAPI','https://learn.microsoft.com/en-us/windows-hardware/drivers/install/setupapi'),
('Microsoft Update Catalog','https://www.catalog.update.microsoft.com/'),
('Dell catálogos de driver pack','https://www.dell.com/support/kbdoc/en-us/000122176/driver-pack-catalog'),
('Driver Booster — referência funcional, marketing','https://www.iobit.com/en/driver-booster.php'),
('AMD drivers oficiais','https://www.amd.com/en/support/download/drivers.html'),
('NVIDIA drivers oficiais','https://www.nvidia.com/Download/index.aspx'),
('Intel fontes oficiais','https://www.intel.com/content/www/us/en/download-center/home.html'),
('DiRollbackDriver','https://learn.microsoft.com/en-us/windows/win32/api/newdev/nf-newdev-dirollbackdriver'),
('PDH CollectQueryData','https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhcollectquerydata'),
('PDH timestamp','https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhcollectquerydatawithtime'),
('CPU time versus utility','https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/cpu-usage-exceeds-100'),
('GPU Task Manager','https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/'),
('RAM GlobalMemoryStatusEx','https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-globalmemorystatusex'),
('WPF threading','https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/threading-model'),
('Lucide license','https://lucide.dev/license'),
('Lucide icons','https://lucide.dev/icons/'),
('GetSystemTimes','https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes'),
('GetDiskFreeSpaceEx','https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getdiskfreespaceexw'),
('PDH English counter','https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhaddenglishcounterw'),
('Volume disk extents','https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ni-winioctl-ioctl_volume_get_volume_disk_extents')]
for i,(name,url) in enumerate(newsrc,184):src[f'S{i}']={'name':name,'url':url,'review':'Referência técnica candidata 18/12/2026; verificar versão, contrato, licença e capacidade no código real; não implica homologação.'}
write('sources.json',src)
newac=[
('CPU','Boost nativo sem Ryzen Master/instalador externo; sem escrita física; botões comprovam alteração PowrProf.'),
('CPU','Detectar AC/DC, índices, OEM, Zen/Intel/ARM, sensor/limite; indisponível quando incerto, não prometer clock fixo.'),
('CPU','Plano máximo CA: clone OEM, min/max 100 somente suportado, EPP 0 se suportado; preserve boost OEM, DC e thermal.'),
('CPU','Adaptativo mantém mínimo OEM, máximo suportado e EPP validado; nenhum perfil confunde boost com OC.'),
('CPU','Plano gerenciado único compõe estacionamento separado; repetir não clona de novo; não perde configurações.'),
('CPU','Journal antes, readback GUID/índices, falha parcial compensada CAS; restore anterior não sobrescreve mudança externa.'),
('CPU','Mudança de tomada, sensor degradado, WHEA, temperatura, limite ou watchdog: interromper/reverter conforme política homologada; sem threshold universal.'),
('CPU','Reiniciar/login/upgrade: configuração persistida, reapply opcional somente R1 homologada, sem alterar durante boot desautorizado.'),
('CPU','Benchmark sustentado temperatura, consumo, clock observado, FPS/1% low e frametime; sem ganhos inventados.'),
('Drivers','Inventário PnP offline mesmo sem WUA; ausente código 28, problema/unknown distintos, sem falso atualizado.'),
('Drivers','Provedores oficiais independentes/WUA opcional/import local separados; sem reativar WUA, sem alterar serviço crítico.'),
('Drivers','Feed assinado com chave dedicada e configuração real; expiração, revogação, sequência/rollback, assinatura inválida e cache stale bloqueiam instalação.'),
('Drivers','Match exato hardware/subsystem/modelo OEM, arquitetura, build, classe, pacote/INF; ambíguo bloqueia.'),
('Drivers','URLs HTTPS allowlist, pin de chave de manifesto, hash pacote, arquivo e CAT; rejeitar redirect externo, tamper, path traversal e extração insegura.'),
('Drivers','Verificar assinatura e cadeia/revogação via OS; nenhuma exceção por hash correto ou modo teste; sem driver próprio/firmware.'),
('Drivers','Prévia afetados, rank, backup verificável, EULA, consentimento individual; sem game/live; crítico bloqueado até homologação específica.'),
('Drivers','PnPUtil/DiInstallDriver sem force/reboot, um INF validado; qualquer dispositivo adicional exige nova prévia/consentimento.'),
('Drivers','Readback versão/published INF/provider/status por instância; saída 0 não prova instalação; reinício requerido distinto de concluído.'),
('Drivers','Rollback nativo só se backup suportado e verificado, conflito/sem backup bloqueia; não deletar Driver Store, não prometer recuperação.'),
('Drivers','Pacote oficial importado local segue mesmos gates sem WUA; catálogo não provisionado mostra estado e import, sem inventar cobertura.'),
('Drivers','Driver OEM/multicomponente/DCH exigindo instalador, servicing/Windows Update ou firmware: bloqueado até adapter oficial homologado; nenhum EXE arbitrário.'),
('Métricas','Coletor único persistente; seq, janela monotônica, UTC, proveniência/qualidade; primeira amostra delta warming, invalid=N/D.'),
('Métricas','CPU PDH janela 1s, Total e utilizações distintas; fallback multi-grupo validado; comparação fonte e janela equivalentes.'),
('Métricas','GPU por LUID e engine, máximo de engine agregado, sem soma de porcentagens, VRAM separada e N/D quando indisponível.'),
('Métricas','RAM disponível/total mesma amostra e commit separado; processo total versus ativo observado e sem N/D convertido em zero.'),
('Métricas','Disco atividade física por unidade distinta de ocupação de volume; mapa C: e D:; multilocal/unknown claramente identificados.'),
('Métricas','Snapshot atômico header/cards/gráfico; rejeitar stale/out-of-order; latest-wins, sem bloqueio Dispatcher; render só dado novo.'),
('Métricas','Alvos p95 age <=1.5s, ingest-render <=250ms para métricas rápidas; invalid/TTL >3s N/D/stale; medir p95 real.'),
('Métricas','Comparar logs alinhados idle/load/burst/jogo/live; sustained MAE <=3pp, p95 abs <=5pp, lag <=1 janela; não editar amostras para concordar.'),
('Métricas','Coleta de baixa sobrecarga com UI minimizada, suspend/resume, agent stop/reconnect; medir idle e game/live limites 4.0.'),
('UI','Lucide local e pin de versão/licença/SBOM; drivers hard-drive-download, gaming gamepad-2; sem CDN e sem ícone não identificável.'),
('UI','Todas ações e áreas têm label/descrição PT-BR, o que faz/não faz, risco, requisito, estado e reversão quando aplicável; sem texto placeholder.'),
('UI','Teclado, leitores de tela AutomationProperties, foco, escala 100/150/200%, contraste, 4 temas, reduced motion e sons opt-in.'),
('Migração','5.1.1 e 5.1 completas preservadas; nenhum ID perdido, alterações documentadas; nenhuma rota antiga de handoff executável.'),
('Release','Auditoria C# por módulo, teste negativo e correção retest; nenhuma ação aprovada sem evidência; compilação/instalador e matriz Windows reais.'),
('Release','Feed driver e feed app separados e assinados; publisher/URLs/chaves reais pendentes se ausentes; update/upgrade/recovery testados sem WUA quando suportado.')]
ac=csvread('acceptance.csv')
revised={'AC49':'Ofertas oficiais WUA opcionais e feeds OEM/IGNITE assinados/import; hardware ID e ambiguidades; sem oferta não é latest; offline/gerenciado/cancelado.',
'AC50':'Download de oferta oficial selecionada: identidade/rank/política, assinatura OS e manifesto; sem URL arbitrária/firmware/incompatíveis.',
'AC51':'Instalação integrada por fonte compatível, prévia de todos afetados, EULA/consentimento, sem jogo/live, uma vez, reboot explícito e postverify; homologação.',
'AC56':'IGNITE shell agrupado, 11 guias + Configurações, 4 temas, gamepad e header; estacionamento só CPU.',
'AC67':'Ofertas oficiais por hardware ID/instância inequívoca, rank/política/confiança; ausente com/sem oferta; pós-verificar.',
'AC86':'CPU GPU RAM Disco ativo Processos em todas guias; tooltip, proveniência/idade; responsivo, ocupação distinta.',
'AC97':'Download/install selecionado WUA opcional ou fonte oficial independente, EULA/reboot, policy/assinatura e pós-verificação; sem lote/force.'}
for r in ac:
 if r['id'] in revised:r['criterion']=revised[r['id']]
for i,(area,criterion) in enumerate(newac,177):ac.append(dict(id=f'AC{i:02}',area=area,criterion=criterion,status='NOT_RUN',evidence=''))
csvwrite('acceptance.csv',ac)
a=read('actions.json');a['schema_version']='5.5';a['status']='proposed_not_homologated'
def ids(nums,prefix):return [f'{prefix}{n:02}' for n in nums]
def mod(id,desc,acs=(),ss=(),**extra):
 x=next(x for x in a['actions'] if x['id']==id);x['description']=desc;x['ac_ids']=list(dict.fromkeys(x['ac_ids']+ids(acs,'AC')));x['source_ids']=list(dict.fromkeys(x['source_ids']+ids(ss,'S')));x.update(extra)
mod('power.profile.preview','Prévia nativa CA, índices disponíveis, clone único e estado atual; sem prometer GHz.',range(177,184),range(184,191))
mod('power.profile.maximum','Preset nativo máximo CA, clone composto, min/max 100 se homologado, sem alterar tensão/clock físico.',range(177,186),range(184,190))
mod('power.parking.profile','Estacionamento explícito e separado; reconciliar clone sem remover demais escolhas.',[181,182,184],[184,185])
mod('tuning.official.handoff','Retirada: rota legada não executável, usar Boost nativo.',[177,210],[190],mode='retired')
mod('tuning.capability','Compatibilidade de boost/ajustes Windows e sensores; SDK opcional leitura, física bloqueada.',[177,178,185],[190])
mod('drivers.open.official','Retirada: não redirecionar como ação; fonte documentada nos detalhes.',[187,196,210],mode='retired')
mod('drivers.scan.offers','Consultar catálogo validado independente e WUA opcional; declarar cobertura por origem.',[186,187,188,189,196],range(191,204))
mod('drivers.missing.offer','Relacionar oferta independente/ WUA opcional ou import revisado; não inventar oferta.',[186,187,189,196],[191,193])
mod('drivers.update.selected','Instalação nativa pacote oficial validado, ou WUA opcional; prévia de afetados, backup, rank e readback.',range(187,198),range(191,204))
mod('monitor.realtime','Publicador único de snapshots, idade/fonte/qualidade e atividade de disco separada de ocupação.',range(198,207),range(204,210))
mod('cpu.process.snapshot','Total de processos distintos e atividade observada na janela; snapshot compartilhado.',[198,201,203],[204,208])
new=[
('cpu.frequency.inspect','F02','R0','Frequência observada, limites, fonte e qualidade; não promete fixar GHz',[177,178,185],[186,187,190,204]),
('power.profile.adaptive','F02','R1','Preset adaptativo CA clonado, mínimos OEM e EPP validado; estacionamento independente',[178,180,181,182,183,185],[184,185,188,189]),
('drivers.sources.inspect','F19','R0','Estado de catálogos, WUA, import local, cobertura e última verificação',[187,188,196],[191,197,198,199]),
('drivers.catalog.refresh','F19','R0','Consulta explícita e cache de manifesto assinado; nenhum driver instalado',[187,188,189,190],[194,195,197]),
('drivers.package.preview','F19','R0','Verificar escopo, hardware, rank e todos afetados, licença e plano de recuperação',[189,190,191,192,193],[191,192,193,194,195]),
('drivers.package.download','F19','R2','Baixar pacote oficial identificado para staging isolado, sem executar; validar assinatura/hash',[188,189,190,191],[191,194,195]),
('drivers.package.import','F19','R2','Importar pacote local oficial em staging isolado, sem instalar; verificar mesmos gates',[189,190,191,196,197],[191,194,195]),
('drivers.rollback.preview','F19','R0','Diagnosticar backup nativo anterior e conflito sem modificar driver',[195],[203]),
('drivers.rollback.selected','F19','R2','Reverter driver por instância se suporte/backup exato e consentimento; confirmar pós-estado',[192,194,195],[203]),
('monitor.snapshot.inspect','F21','R0','Consultar idade/seq/fonte por campo, acompanhar atraso e perda',[198,203,204,205,206],[204,205,209]),
('monitor.diagnostics','F21','R0','Comparar logs alinhados e medir overhead, sem corrigir artificialmente valores',[199,200,201,202,204,205,206],[204,205,206,207,208,209,212,213,214,215])]
for id,module,risk,description,acs,ss in new:
 a['actions'].append(dict(id=id,module=module,risk=risk,mode='read_only' if risk=='R0' else 'candidate',source_ids=ids(ss,'S'),ac_ids=ids(acs,'AC'),rollback='compare_and_swap' if id=='power.profile.adaptive' else 'none',description=description,approved=False,automatic=False,prerequisites=['capability','scope'] if risk=='R0' else ['capability','scope','explicit_consent','homologated','journal_before_write'],verification='provider_quality' if risk=='R0' else 'observed_post_state'))
write('actions.json',a)
p=read('power_profiles.json');p['version']=2;p['profiles'].append({'id':'adaptive_ac','label':'Desempenho adaptativo (CA)','kind':'clone_candidate','settings':{'PROCTHROTTLEMIN':'preserve OEM','PROCTHROTTLEMAX':100,'PERFEPP':'validated supported index','PERFBOOSTMODE':'preserve OEM'},'not_parking':True,'dc_unchanged':True,'automatic':False});p['clone_owner']='single managed clone of OEM; reconcile choices and journal transaction; not one clone per feature';p['thermal_policy']='known sensor and validated device limits; stop/restore if AC loss, WHEA, thermal or provider fails; never universal limit';p['no_external_tool']=True;p['no_fixed_ghz']=True
write('power_profiles.json',p)
p=read('tuning_policy.json');p.update(version=5,external_handoff=False,cpu_native_power_profiles=['power.profile.maximum','power.profile.adaptive'],cpu_monitoring_sdk='read-only optional, no prerequisite for boost; licensing/capability gated',label='Boost e tuning — ajuste de energia, não OC físico');write('tuning_policy.json',p)
p=read('driver_policy.json');p.update(version=5,source_allowlist=['IGNITE signed curated metadata referencing authorized official HTTPS vendor/OEM packages','offline official INF/CAT package gated','optional WUA respecting policy'],install_path='same gate for signed curated, official import or optional WUA; exact reviewed INF/affected targets; PnPUtil/DiInstallDriver non-force; verify readback',wua_required=False,auto_reenable_wua=False,feed_configured=False,host_allowlist=[],approved_install_actions=[],no_external_redirect=True,critical_default='blocked',rollback='DiRollbackDriver if exact prior device backup exists, otherwise manual recovery status; no silent rollback',package_types=['reviewed_inf_cat','reviewed_vendor_adapter_future_disabled']);p['status']+=['feed_not_configured','manifest_stale','source_unavailable','staged_verified','rank_not_better','not_activated','rollback_unavailable'];p['prohibited']+=['arbitrary EXE','unreviewed OEM/DCH packages','automatic WUA reenable','all-device wildcard install','unapproved affected devices','unsigned feed','catalog scraping'];write('driver_policy.json',p)
p=read('navigation.json');p['version']='5.5-spec';p['cpu_children'][-1]='Boost e tuning';p['drivers_children'].insert(1,'Fontes');p['header'][3]='Disco ativo';icons={'Início':'house','CPU':'cpu','Desempenho':'chart-no-axes-combined','Gaming':'gamepad-2','Rede':'network','Debloat':'list-filter','Aplicativos':'layout-grid','Drivers':'hard-drive-download','Sistema':'sliders-horizontal','Saúde do PC':'shield-check','Recuperação':'history','Configurações':'settings'};p['icons']=icons;write('navigation.json',p)
p=read('background_policy.json');p['never_reapply']+=['tuning.official.handoff','drivers.open.official']+[x[0] for x in new];write('background_policy.json',p)
p=read('flow_contract.json');p['version']=3;p['rules']+=['never launch external tuning software; CPU native power only','driver sources independent optional WUA, signed feed, no reenable','driver install exact affected list and explicit consent; no force/reboot/auto','one immutable sequenced metric snapshot; no stale fake values'];write('flow_contract.json',p)
p=csvread('release_closure.csv');p.extend([{'scope':scope,'status':'BLOCKED','required':req} for scope,req in [('AC177–185 CPU','C# power clone and Windows capability/no SDK install, rollback, thermal and physical matrix'),('AC186–197 drivers','real signed curated feed, license, no-WUA authorized lab, hardware rank/rollback matrix'),('AC198–206 metrics','independent time-aligned traces, UI pipeline, CPU/GPU/disk capture and overhead'),('AC207–212 release','4-theme runtime/accessible UI, final C# audit/build/signed installer, app and driver feeds')]]);csvwrite('release_closure.csv',p)
# Local-only icon contract; exact pinned package version decided and committed by executor.
write('ui_icons.json',{'library':'Lucide','license':'ISC + upstream MIT notices as applicable','source':'S210','version_pin':None,'distribution':'local generated XAML Geometry from reviewed SVG paths; no CDN; pin at integration','stroke':2,'sizes':[16,20,24],'nav':icons,'actions':{'apply':'check','preview':'clipboard-list','scan':'scan-search','download':'download','restore':'undo-2','warning':'triangle-alert','info':'info','driver':'hard-drive-download','cpu':'cpu','monitor':'activity','game':'gamepad-2'},'accessibility':'label + AutomationProperties.Name/HelpText; no icon-only destructive action'})
# Descriptions are real action-specific catalog text, with replacing inherited generic entries.
specific={'fps.capture':'Capturar FPS e frametimes com ETW/PresentMon quando suportado, sem injeção.','gaming.rules.apply':'Aplicar regras de carga temporárias homologadas e escolhidas; restaurar no fim da sessão.','background.startup':'Configurar início no logon e agente de bandeja opcional.','profile.restore.compare':'Restaurar valores registrados se ainda correspondem ao estado aplicado pelo Ignite.','diagnostics.etw':'Capturar diagnóstico ETW por intervalo limitado e consentido.','gpu.vendor.tuning.auto':'Solicitar ajuste automático via SDK oficial de GPU, somente hardware aprovado.','app.update.check':'Consultar versão e manifesto assinado do aplicativo, separado dos drivers.','app.update.download':'Baixar versão do Ignite validada por manifesto e assinatura.','app.update.install':'Instalar versão assinada do Ignite; preservar dados e caminho de recuperação.','hud.local.preferences':'Salvar posição, métricas e acessibilidade do visor de FPS.','security.yarax.scan':'Buscar indicadores por regras YARA-X; não é veredito de infecção nem remove arquivo.'}
actionhelp={}
for x in a['actions']:
 desc=specific.get(x['id'],x['description']).strip();risk=x['risk'];ret=x['mode']=='retired'
 actionhelp[x['id']]={'description':desc,'risk':risk,'does_not':'Não executa a rota legada.' if ret else ('Não altera configurações do Windows.' if risk=='R0' else 'Não garante ganho de FPS ou compatibilidade universal; não executa sem confirmação e capacidade.'),'requirements':x['prerequisites'],'state':'retired' if ret else 'not_verified','rollback':x['rollback'],'sources':x['source_ids'],'acceptance':x['ac_ids']}
navhelp=dict(zip(icons,['Saúde e indicadores em tempo real; ciclo seguro com prévia.','Topologia, estacionamento, energia e boost nativo.','Monitoração, GPU, memória, processos e diagnóstico.','Perfis por jogo, FPS, benchmark e jogo + live.','DNS por adaptador e testes de conectividade.','Selecionar componentes opcionais e rever dependências.','Inventário e desinstalação oficial suportada.','Dispositivos, drivers ausentes, ofertas e fontes verificadas.','Preferências, armazenamento e recursos Windows.','Scans, integridade, disco, reparos e cofre.','Histórico de alterações, recuperação e reversão.','Temas, agente, métricas e atualização do Ignite.']))
write('function_help.json',{'language':'pt-BR','areas':navhelp,'actions':actionhelp,'mandatory_runtime':'show effect, limitations, scope, prerequisites, risk, rollback, source and current state; localize dynamic errors; no placeholder'})
write('metrics_policy.json',{'publisher':'one agent, immutable sequenced snapshots, bounded latest-wins channel','clock':'monotonic QPC/Stopwatch + UTC','interval_ms':1000,'optional_ms':500,'process_ms':2000,'capacity_ms':60000,'fast_ttl_ms':3000,'age_p95_target_ms':1500,'render_p95_target_ms':250,'sustained_mae_target_pp':3,'sustained_p95_abs_target_pp':5,'lag_target_intervals':1,'first_delta':'warming','invalid':'N/D','ui_atomic':True,'allow_out_of_order':False,'cpu':'PDH Processor Information(_Total) % Processor Time; Utility distinct if available; validated fallback only','gpu':'per LUID, maximum aggregated engine; no summed engine percents','disk':'100 - valid % Idle Time per physical disk; map volume separately','storage':'GetDiskFreeSpaceEx total and total free per volume; separate from activity','ram':'GlobalMemoryStatusEx total/available; commit separate','process':'total snapshot; active observed in matching interval; unknown separate','idle_agent_cpu_target_pct':0.5,'idle_agent_private_target_mb':60,'ui_ws_target_mb':150,'game_capture_cpu_target_pct':1,'all_targets_not_measured':True})
write('driver_feed_policy.json',{'configured':False,'manifest_url':None,'public_key':None,'allowed_hosts':[],'app_feed_separate':True,'signed_payload':'exact canonical bytes; detached signature; approved algorithm and provisioned dedicated public key','sequence_monotonic':True,'expiry_required':True,'revocation_required':True,'offline_cache':'read-only after expiry; import official packages independently gated','download':'direct vendor HTTPS approved endpoints; exact hash and OS package/catalog trust','hardware_upload_default':False,'no_automatic_install':True,'no_unreviewed_mirrors':True,'production_gate':'owner hosting + signed data + legal provenance + hardware matrix'})
write('driver_manifest_example.json',{'schema_version':1,'configured':False,'sequence':None,'issued_utc':None,'expires_utc':None,'key_id':None,'signature':None,'revoked_package_ids':[],'packages':[],'note':'EXEMPLO INATIVO; nunca aceitar como feed de produção'})
write('driver_manifest_schema.json',{'$schema':'https://json-schema.org/draft/2020-12/schema','type':'object','required':['schema_version','configured','sequence','issued_utc','expires_utc','key_id','signature','revoked_package_ids','packages'],'properties':{'schema_version':{'const':1},'configured':{'const':True},'sequence':{'type':'integer','minimum':1},'issued_utc':{'type':'string','format':'date-time'},'expires_utc':{'type':'string','format':'date-time'},'key_id':{'type':'string','minLength':1},'signature':{'type':'string','minLength':1},'revoked_package_ids':{'type':'array','items':{'type':'string'}},'packages':{'type':'array','items':{'type':'object','required':['id','hardware_ids','subsystem_ids','oem_models','arch','build_min','build_max','class','version','type','url','sha256','inf','cat_sha256','publisher','license','release_notes'], 'properties':{'id':{'type':'string'},'hardware_ids':{'type':'array','minItems':1,'items':{'type':'string'}},'subsystem_ids':{'type':'array','items':{'type':'string'}},'oem_models':{'type':'array','items':{'type':'string'}},'arch':{'enum':['x64','arm64','x86']},'build_min':{'type':'integer'},'build_max':{'type':'integer'},'class':{'type':'string'},'version':{'type':'string'},'type':{'const':'reviewed_inf_cat'},'url':{'type':'string','pattern':'^https://'},'sha256':{'type':'string','pattern':'^[a-fA-F0-9]{64}$'},'inf':{'type':'string','pattern':'^[^/\\\\]+[.]inf$'},'cat_sha256':{'type':'string','pattern':'^[a-fA-F0-9]{64}$'},'publisher':{'type':'string'},'license':{'type':'string'},'release_notes':{'type':'string'}}}}}})
print(len(a['actions']),len(ac),len(src))
