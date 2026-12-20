import csv,json
from pathlib import Path
R=Path(__file__).resolve().parents[1];C=R/'catalog'; B=R/'baseline_5.5_delta/catalog'
def read(n):return json.loads((B/n).read_text())
def write(n,d):(C/n).write_text(json.dumps(d,ensure_ascii=False,indent=2)+'\n')
def rows(n):return list(csv.DictReader((B/n).open()))
def csvw(n,rs):
 with (C/n).open('w',newline='') as f:
  w=csv.DictWriter(f,fieldnames=list(rs[0]));w.writeheader();w.writerows(rs)
s=read('sources.json')
sources=[
 ('AMD Ryzen 5 5500: clock base e boost','https://www.amd.com/pt/support/downloads/drivers.html/processors/ryzen/ryzen-5000-series/amd-ryzen-5-5500.html'),
 ('Microsoft: Service host grouping','https://learn.microsoft.com/en-us/windows/application-management/svchost-service-refactoring'),
 ('Microsoft: hibernação','https://learn.microsoft.com/en-us/troubleshoot/windows-client/setup-upgrade-and-drivers/disable-and-re-enable-hibernation'),
 ('Microsoft: powercfg options','https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/powercfg-command-line-options'),
 ('Microsoft: automatic layout WPF','https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/use-automatic-layout-overview'),
 ('Microsoft: Grid layout WPF','https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/how-to-use-a-grid-for-automatic-layout'),
 ('Microsoft: service config','https://learn.microsoft.com/en-us/windows/win32/services/service-configuration'),
 ('Microsoft: SCM enumeration','https://learn.microsoft.com/en-us/windows/win32/services/service-installation-removal-and-enumeration'),
 ('Microsoft: service rights','https://learn.microsoft.com/en-us/windows/win32/services/service-security-and-access-rights'),
 ('Microsoft: services IoT only (not desktop allowlist)','https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services'),
 ('WinUtil — inspect source only','https://github.com/ChrisTitusTech/winutil'),
 ('Win11Debloat — inspect source only','https://github.com/Raphire/Win11Debloat'),
 ('Sycnex archived Windows10Debloater — inspect source only','https://github.com/Sycnex/Windows10Debloater'),
 ('Google Antigravity agent skills','https://antigravity.google/docs/skills/'),
 ('Quick CPU scaling and boost policy','https://coderbag.com/product/quickcpu/docs/general-performance-settings'),
 ('Microsoft: PERFBOOSTMODE','https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfboostmode'),
 ('Microsoft: service config details','https://learn.microsoft.com/en-us/windows/win32/api/winsvc/nf-winsvc-queryserviceconfig2w'),
 ('Microsoft: PDH counters','https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhcollectquerydatawithtime')]
for i,(name,url) in enumerate(sources,216):s[f'S{i}']={'name':name,'url':url,'review':'referência técnica para 6.0; conferir documentação versão/licença e matriz real antes de homologar; não implica aprovação'}
write('sources.json',s)
ac=rows('acceptance.csv')
new=[
('Debloat','Inventário completo paginado/virtualizado via SCM; todos serviços presentes consultáveis, não inventar candidatos.'),
('Debloat','Checkbox two-way por ID estável e estado elegível; marcar/desmarcar individual, espaço/teclado; nenhuma mutação antes da revisão.'),
('Debloat','Separar elegível, protegido, já otimizado, desconhecido, ausente e em uso; checkbox indisponível explica motivo e permite expandir detalhes.'),
('Debloat','Selecionar todos elegíveis do filtro e limpar seleção; exclusões manuais preservadas após filtros/refresh; invalida consentimento quando muda identidade/estado.'),
('Debloat','Preset recomendado somente nativos opcionais homologados na build/edição e recurso não usado; default sem aplicar automaticamente, zero é resultado válido.'),
('Debloat','Serviço desativado não vira Manual automaticamente; só proposta explícita; estado protegido/sem suporte nunca selecionável.'),
('Debloat','Dependências bidirecionais/trigger, tipo nativo confiável, atividade, políticas, serviço ou feature usada, prazo de validade: falha fechada.'),
('Debloat','Manual quando suficiente; desativar só candidato comprovado e confirmação específica R2; não parar serviço ativo automaticamente nem apagar serviço.'),
('Debloat','Snapshot configuração exata e journal, readback e reversão CAS, conflitos preservados; configuração e estado runtime distintos, reboot informado.'),
('Debloat','Análise estática anexos: hash, inventário, criptografia e limites; não executar ou distribuir binários/scripts; curadoria de ações auditadas isoladas.'),
('Debloat','Inventário por categorias apps, tarefas, serviços, recursos, privacidade, armazenamento; AppX por package identity e escopo; proteção Store, Xbox, WebView2, update e AV.'),
('Debloat','Matriz serviços Windows 10/11 build/edição, jogos, rede, áudio, troca de política/periféricos; benchmark e rollback, sem ganho prometido.'),
('UX','Linguagem simples: mapear códigos e textos técnicos a ação, efeito, risco, recuperação; detalhes avançados preservam IDs e hash, sem jargão padrão.'),
('UX','Redimensionamento dinâmico por DIP: Grid Auto/*, wrap, scroll, sidebar compacta, tabelas/cards adaptados, botões não se sobrepõem ou somem.'),
('UX','Testar 1920×1080, 1366×768, 1024×768 e 800×600 DIP conforme área da janela, DPI 100/125/150/200%, maximizar/restaurar/minimizar e teclado.'),
('UX','Clique feedback p95 <=100ms alvo; processamento assíncrono e eventos de progresso/estado real, sem contagem fictícia, sem bloqueio de UI.'),
('UX','Operação cancelada/partial/failed/restart/unknown e confirmação distinta; reconectar, journal e readback; sem cancelar mutação crítica à força.'),
('CPU','Exibir frequência base, boost de fábrica por SKU fonte oficial e frequência efetiva observada com janela/qualidade; não confundir base com máximo.'),
('CPU','Comparar plano ativo atual versus plano Quick CPU capturado por usuário em leitura, GUID dry-run, AC/DC, índices e unidade, provenance e capabilities.'),
('CPU','Diagnosticar boost desabilitado/limite de frequência/política, firmware não exposto, temperatura, driver e fonte; N/D quando não mensurável.'),
('CPU','Preset boost explícito somente modo oficialmente suportado e permitido; preservar limites de fábrica/OEM, thermal/DC/parking; não força clock/SMU/MSR.'),
('CPU','Testar plano clone reconciliado e readback, troca AC e regressão, comparar P50/P95 clocks sustentados e efetivos, temperaturas, FPS/frametime; sem fixar 4,2.'),
('Sistema','Inventário leitura chave SvcHostSplitThresholdInKB e tipo/presença; detectar RAM física, agrupamento observado e unidade; mostrar risco isolamento.'),
('Sistema','SvcHost agrupamento somente diagnóstico de produção; experimento R2 exclusivamente ambiente descartável autorizado com documentação e matriz; nunca default/one-click.'),
('Sistema','Hibernação opção separada em armazenamento/energia; detectar capacidade, estado e espaço real, avisar perda hibernação/fast startup/hybrid sleep e impacto laptop.'),
('Sistema','Hibernação desativar/reverter via powercfg suportado, confirmação R2 e snapshot estado/tipo/tamanho quando disponível; rever se restore não comprovável; medir espaço e readback.'),
('Drivers','Modo padrão consulta exclusivamente feed independente curado e catálogo local; nenhuma chamada WUA implícita, nem quando feed ausente/offline.'),
('Drivers','WUA isolado em opção avançada opt-in explícita por consulta; prova provider trace + tests com WUA indisponível; não reativar nem desativar WUA.'),
('Drivers','Pipeline de publicação real e manifesto assinado, fonte OEM/vendor com licenças verificadas, revogação e cobertura; sem fake URL/chave/provider.'),
('Drivers','Exibir fonte real, cobertura, validade, versão ativa e proposta, estado por dispositivo; no feed/no offer != atualizado; importação offline independente.'),
('Drivers','Sem WUA, testar driver real autorizado com PnP intacto, ranking, todos afetados consentidos, readback, rollback e rejeição pacote inválido; sem servidor terceiros não auditado.'),
('Release','Preservar íntegros 212 AC e revisões 5.5, novos AC rastreados; remover UI legada que engana (rótulos, WUA default, seleção, boost).'),
('Release','Auditoria .NET Windows real, profiling, hardware, drivers, jogos e layout, anexos não executados, fontes de vídeo não confirmadas não viram ações.')]
for i,(area,criterion) in enumerate(new,213):ac.append(dict(id=f'AC{i}',area=area,criterion=criterion,status='NOT_RUN',evidence=''))
csvw('acceptance.csv',ac)
a=read('actions.json');a['schema_version']='6.0';a['status']='proposed_not_homologated'
def modify(id,desc,acs,ss=()):
 x=next(x for x in a['actions'] if x['id']==id);x['description']=desc;x['ac_ids']=list(dict.fromkeys(x['ac_ids']+[f'AC{i}' for i in acs]));x['source_ids']=list(dict.fromkeys(x['source_ids']+[f'S{i}' for i in ss]))
modify('service.inspect','Inventariar serviços presentes, estado e dependências; elegibilidade com motivo e origem.',range(213,225),[222,223,224,225])
modify('debloat.selection.preview','Prévia real por seleção explícita de IDs elegíveis, filtros e exclusões; nenhum efeito oculto.',range(214,222),[222,223])
modify('drivers.scan.offers','Procurar exclusivamente catálogo independente por padrão; WUA só escolha avançada explícita; declarar cobertura por origem.',range(239,244))
modify('drivers.catalog.refresh','Atualizar catálogo independente assinado, sem chamar WUA ou instalar driver.',range(239,244))
modify('drivers.sources.inspect','Estado de feed independente, importação local e WUA avançado não padrão.',range(239,243))
modify('power.profile.maximum','Usar desempenho máximo nativo somente se homologado; diagnóstico e comparação antes de afirmar boost.',range(230,235),[216,230,231])
modify('cpu.frequency.inspect','Frequência base/boost de fábrica e frequência observada com fonte, qualidade e janela.',range(230,235),[216,230,231,233])
modify('registry.inspect','Leitura de valores allowlist; agrupamento SvcHost diagnóstico separado, nenhuma escrita padrão.',[235,236],[217])
newactions=[
('service.optional.native.manual','F08','R1','Configurar Manual apenas serviço nativo homologado, opcional e elegível; não iniciar/parar serviço ocultamente.',[214,217,219,220,221,224],[222,223,224,225],'compare_and_swap'),
('service.optional.native.disable','F08','R2','Desativar inicialização de serviço opcional Microsoft somente se seleção, prévia e gates específicos aprovados.',[214,217,219,220,221,224],[222,223,224,225],'compare_and_swap'),
('service.restore.selected','F08','R1','Restaurar configuração original de serviços modificados pelo IGNITE, com verificação de conflitos.',[221,224],[222,223],'compare_and_swap'),
('power.profile.compare','F02','R0','Comparar plano ativo e referência capturada pelo usuário; apenas leitura de índices e fonte.',[230,231,232],[216,230,231],'none'),
('power.profile.boost.factory','F02','R1','Favorecer boost de fábrica habilitado e suportado; sem overclock físico, sem impor clock fixo.',[230,231,232,233,234],[216,230,231],'compare_and_swap'),
('system.svchost.inspect','F09','R0','Consultar agrupamento de serviços e registro em leitura; mostrar possíveis custos de isolamento.',[235,236],[217],'none'),
('system.hibernate.inspect','F16','R0','Verificar hibernação, suporte, espaço e estado atual; não alterar.',[237,238],[218,219],'none'),
('system.hibernate.disable','F16','R2','Desativar hibernação somente com confirmação e recuperação previamente verificadas.',[237,238],[218,219],'compare_and_swap'),
('system.hibernate.restore','F16','R2','Restaurar hibernação original e configuração suportada; não substituir mudanças externas.',[237,238],[218,219],'compare_and_swap'),
('drivers.scan.wua.explicit','F19','R0','Consultar WUA exclusivamente em função separada e explicitamente solicitada; não fallback.',[239,240,242,243],[191,194],'none')]
for id,m,risk,desc,acs,ss,rb in newactions:
 a['actions'].append(dict(id=id,module=m,risk=risk,mode='read_only' if risk=='R0' else 'candidate',source_ids=[f'S{i}' for i in ss],ac_ids=[f'AC{i}' for i in acs],rollback=rb,description=desc,approved=False,automatic=False,prerequisites=['capability','scope'] if risk=='R0' else ['capability','scope','explicit_consent','homologated','journal_before_write','policy','dependencies','evidence'],verification='provider_quality' if risk=='R0' else 'observed_post_state'))
write('actions.json',a)
p=read('debloat_categories.json');p['version']=3
for g in p['groups']:
 if g['name']=='Serviços':g.update(scope='inventário completo; nativos opcionais homologados + terceiros separados',risk='R1 Manual / R2 Disabled condicionado',actions=['service.inspect','service.optional.native.manual','service.optional.native.disable','service.restore.selected','service.optional.thirdparty'])
p['presets']=['Diagnóstico','Recomendado — serviços opcionais do Windows','Gaming','Personalizado']
p['selection'].update(identity='service internal name + machine/build + configuration version',checkbox_binding='two-way by stable ID, checked only if eligible',refresh='retain explicit exclusions; stale selection invalidates preview, never autoapply',already_safe='disabled or intended state -> no-op, never change Disabled to Manual by default')
write('debloat_categories.json',p)
# Candidate discovery inventory only. No approval or command payload.
candidates=[
('RetailDemo','Demonstração de loja','Modo de demonstração','candidate'),
('MapsBroker','Mapas offline','Downloads e manutenção de mapas','candidate'),
('Fax','Fax','Envio e recebimento de fax','candidate'),
('RemoteRegistry','Registro remoto','Administração remota; verificar gestão corporativa','context_only'),
('WMPNetworkSvc','Compartilhamento de mídia','Compartilhar biblioteca em rede','candidate'),
('HomeGroupListener','Grupo doméstico legado','Somente quando presente na build antiga','candidate'),
('HomeGroupProvider','Grupo doméstico legado','Somente quando presente na build antiga','candidate'),
('PhoneSvc','Integração com telefone','Verificar Vincular ao Celular e telefonia','context_only'),
('WalletService','Carteira','Carteira e pagamentos','context_only'),
('icssvc','Hotspot móvel','Compartilhamento da conexão','context_only'),
('SharedAccess','Compartilhamento de internet','Conexão, virtualização, VPN e firewall interações','protected'),
('XblAuthManager','Autenticação Xbox','Xbox/Game Pass/Store','context_only'),
('XblGameSave','Salvamento Xbox','Jogos e nuvem','context_only'),
('XboxNetApiSvc','Rede Xbox','Multiplayer','context_only'),
('XboxGipSvc','Acessórios Xbox','Controles e periféricos','context_only'),
('WSearch','Pesquisa do Windows','Busca, indexação, e-mail','context_only'),
('SysMain','Inicialização otimizada','Cache, IO; medir antes de qualquer ajuste','context_only'),
('Spooler','Fila de impressão','Impressão e PDF','context_only'),
('bthserv','Bluetooth','Áudio, periféricos, controles','protected'),
('WbioSrvc','Biometria','Windows Hello e autenticação','protected'),
('lfsvc','Localização','Aplicativos e permissões de localização','context_only'),
('WiaRpc','Eventos de imagem','Scanners e dispositivos','context_only'),
('stisvc','Aquisição de imagens','Scanners e câmeras','context_only'),
('SEMgrSvc','Pagamentos e NFC','Hardware e pagamentos','context_only'),
('wisvc','Windows Insider','Insider e atualizações','protected'),
('DiagTrack','Diagnóstico e experiência','Telemetria por preferências suportadas separadas','protected'),
('dmwappushservice','Gerenciamento móvel','MDM e dependências','protected'),
('InstallService','Instalação da Store','Store e apps','protected'),
('wuauserv','Windows Update','Atualizações e segurança','protected'),
('WinDefend','Microsoft Defender','Segurança','protected')]
write('service_candidates_60.json',{'version':1,'scope':'discovery hints, not allowed actions; Microsoft IoT reference not desktop approval','approved_ids':[],'all_services_inventory':True,'default_selection':'only verified candidates after inventory; normally zero until homologation','entries':[dict(service_hint=id,label=label,purpose=purpose,classification=kind,approved=False,source='S225',condition='validate present/build/edition/identity/feature and dependency/management use; only documented and homologated') for id,label,purpose,kind in candidates]})
write('service_selection_policy.json',{'eligible_states':['candidate_homologated'],'blocked_states':['protected','unknown','already_desired','absent','in_use','policy_managed','dependency_unknown','not_homologated'],'select_mode':'explicit_two_way_by_id','manual_exclusions_preserved':True,'check_all_visible_eligible':True,'clear_selection':True,'no_enable_on_noop':True,'never_stop_active_automatically':True,'preview_frozen':True,'native_manual_risk':'R1','native_disable_risk':'R2','default_services_write_allowlist':[],'restore':'CAS exact prior fields; no automatic start; separate runtime status','criteria':'AC213–224'})
p=read('power_profiles.json');p['version']=3;p['profiles'].append({'id':'factory_boost_ac','label':'Boost de fábrica','kind':'clone_candidate','settings':{'PROCTHROTTLEMIN':'validated OEM or explicit approved preset','PROCTHROTTLEMAX':100,'PERFEPP':'supported validated index','PERFBOOSTMODE':'enabled documented supported choice, only on explicit consent and OEM policy permits','PROCFREQMAX':'inspect effective cap; no unconditional removal'},'not_parking':True,'dc_unchanged':True,'automatic':False});p['compare']='read-only user-provided Quick CPU plan or captured active plan, no importing unreviewed values';p['frequency']='base, vendor up-to max, observed effective clock and quality distinct';write('power_profiles.json',p)
p=read('registry_policy.json');p['schema_version']=2;p['areas'].append({'id':'svchost_grouping','mode':'read_only','source_ids':['S217'],'key':'HKLM\\SYSTEM\\CurrentControlSet\\Control','value':'SvcHostSplitThresholdInKB','note':'read only; no write action in release catalog; experiment not implemented except isolated authorized research'});write('registry_policy.json',p)
write('system_energy_policy.json',{'hibernate':{'default':'read_only','action':'powercfg native documented with exact fixed args; no arbitrary commands','risk':'R2','require':['supported','type_size_restore_known','consent','homologated','journal','no_policy_conflict','not_game_live'],'warnings':['hibernate unavailable','fast startup unavailable','hybrid sleep protection loss','not FPS optimization'],'automatic':False,'on_boot':False,'one_click':False,'rollback':'restore prior enabled/type/size via supported API only; readback and CAS; block uncertainty'},'svchost':{'mode':'read_only','no_release_write':True,'experimental_lab_only':True,'source':'S217','benefit_not_guaranteed':True}})
p=read('driver_policy.json');p['version']=6;p['default_query_provider']='ignite_signed_catalog';p['fallback_to_wua']=False;p['wua_advanced_opt_in_per_scan']=True;p['independent_path_required_for_release']=True;p['wua_calls_default_scan']=0;write('driver_policy.json',p)
p=read('driver_feed_policy.json');p['default_provider']='ignite_signed_catalog';p['wua_implicit_fallback']=False;p['production_gate']='real configured endpoint + distinct signing keys + licensed curated metadata + allowlisted OEM sources + live independent install evidence; if absent BLOCKED';write('driver_feed_policy.json',p)
p=read('background_policy.json');p['never_reapply'] += [x[0] for x in newactions];write('background_policy.json',p)
p=read('flow_contract.json');p['version']=4;p['rules']+=['native service changes only approved explicit selected items; no disabled-to-manual noop', 'default driver scan provider independent; never WUA fallback','hibernate R2 separate, no one click or boot','svchost read-only in production','async progress honest; p95 feedback target 100ms'];write('flow_contract.json',p)
p=read('navigation.json');p['version']='6.0-spec';p['cpu_children'][-1]='Boost e desempenho';p['drivers_children'].insert(1,'Catálogo independente');p['drivers_children'].remove('Fontes');p['responsive']='sidebar compact/drawer, tabs wrap or overflow menu, content scroll, action footer dock; never overlap';write('navigation.json',p)
p=read('design_tokens.json');p['version']='6.0';p['responsive_breakpoints_dip']={'expanded':1200,'compact':960,'stacked_below':960,'minimum_target':{'width':800,'height':600}};write('design_tokens.json',p)
h=read('function_help.json')
risk={'R0':'Só consulta','R1':'Alteração reversível','R2':'Atenção: mudança importante'}
p=read('ui_icons.json');write('ui_icons.json',p)
for x in a['actions']:
 if x['id'] not in h['actions']:
  h['actions'][x['id']]={'description':x['description'],'risk':x['risk'],'does_not':'Não realiza alteração sem confirmação e homologação.' if x['risk']!='R0' else 'Apenas consulta; não muda o Windows.','requirements':x['prerequisites'],'state':'not_verified','rollback':x['rollback'],'sources':x['source_ids'],'acceptance':x['ac_ids']}
 else:
  z=h['actions'][x['id']]
  if x['id'] in {'service.inspect','debloat.selection.preview','drivers.scan.offers','drivers.catalog.refresh','drivers.sources.inspect','power.profile.maximum','cpu.frequency.inspect','registry.inspect'}:z.update(description=x['description'],sources=x['source_ids'],acceptance=x['ac_ids'])
 h['actions'][x['id']]['display_risk']=risk[x['risk']]
h['mandatory_runtime']='UI normal em linguagem simples; ids, hash, R0/R1/R2, CAS, GUID e códigos apenas em detalhes avançados/relatório; não ocultar riscos reais; tooltips/accessibility'
write('function_help.json',h)
write('plain_language_60.json',{'default':'simple_pt_BR','advanced_opt_in':True,'examples':{'snapshot':'Cópia das configurações anteriores','SHA-256':'Verificação da integridade','CAS':'Restaurar sem sobrescrever outras alterações','R0':'Só consulta','R1':'Alteração reversível','R2':'Atenção: mudança importante','CA':'Na tomada','DC':'Na bateria','GUID':'Identificação do plano','CPMinCores':'Núcleos disponíveis','EPP':'Preferência de energia','PERFBOOSTMODE':'Modo turbo','readback':'Confirmando alterações','WUA':'Windows Update','INF/CAT':'Pacote e assinatura do driver','SvcHostSplitThresholdInKB':'Agrupamento de serviços (avançado)'},'must_keep_technical_details_in_audit':True,'avoid':'never expose naked IDs as labels; do not obscure safety and exact scope'})
p=rows('release_closure.csv')
for scope,req in [('AC213–224','SCM real, checkbox UI tests, service matrix and rollback; anexos estáticos'),('AC225–229','WPF UI responsive, locale, tests real p95 and progress'),('AC230–234','hardware Ryzen/Intel, plan comparison and clocks, benchmark'),('AC235–238','read-only registry diagnostics, supported hibernation matrix; no unsafe mutation'),('AC239–243','real independent feed, no implicit WUA traces, official driver install/rollback'),('AC244–245','source C#, Windows build, real tests, independent audit')]:p.append(dict(scope=scope,status='BLOCKED',required=req))
csvw('release_closure.csv',p)
with (C/'traceability_template.csv').open('w',newline='') as f:
 w=csv.writer(f);w.writerow(['ac_id','action_ids','criterion','source_file','test','evidence','status','owner'])
 for x in ac:w.writerow([x['id'],';'.join(y['id'] for y in a['actions'] if x['id'] in y['ac_ids']),x['criterion'],'','','','NOT_RUN',''])
print(len(a['actions']),len(ac),len(s),len(candidates))
