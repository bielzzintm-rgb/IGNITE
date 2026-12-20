from pathlib import Path
import json,csv
R=Path(__file__).resolve().parents[1];C=R/'catalog';B=R/'baseline_5.1_delta/catalog'
def j(n):return json.loads((B/n).read_text())
def write(n,v):(C/n).write_text(json.dumps(v,indent=2,ensure_ascii=False)+'\n')
def rows(n):
 with (B/n).open() as f:return list(csv.DictReader(f))
def save(n,rs):
 with (C/n).open('w',newline='') as f:
  w=csv.DictWriter(f,fieldnames=list(rs[0]));w.writeheader();w.writerows(rs)
sources=j('sources.json')
urls=[
('DNS Jumper official reference','https://www.sordum.org/7952/dns-jumper-v2-3/'),
('DnsClient.NET Apache-2.0','https://github.com/MichaCo/DnsClient.NET'),
('GetInterfaceDnsSettings','https://learn.microsoft.com/en-us/windows/win32/api/netioapi/nf-netioapi-getinterfacednssettings'),
('SetInterfaceDnsSettings','https://learn.microsoft.com/en-us/windows/win32/api/netioapi/nf-netioapi-setinterfacednssettings'),
('DNS_INTERFACE_SETTINGS','https://learn.microsoft.com/en-us/windows/win32/api/netioapi/ns-netioapi-dns_interface_settings'),
('Get-DnsClientServerAddress','https://learn.microsoft.com/en-us/powershell/module/dnsclient/get-dnsclientserveraddress'),
('Set-DnsClientServerAddress','https://learn.microsoft.com/en-us/powershell/module/dnsclient/set-dnsclientserveraddress'),
('DnsQueryEx request','https://learn.microsoft.com/en-us/windows/win32/api/windns/ns-windns-dns_query_request'),
('Clear DNS client cache','https://learn.microsoft.com/en-us/powershell/module/dnsclient/clear-dnsclientcache'),
('DoH readback','https://learn.microsoft.com/en-us/powershell/module/dnsclient/get-dnsclientdohserveraddress'),
('Cloudflare official addresses','https://developers.cloudflare.com/1.1.1.1/ip-addresses/'),
('Google DNS official','https://developers.google.com/speed/public-dns/docs/using/'),
('Quad9 official services','https://docs.quad9.net/services/'),
('SetPriorityClass','https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setpriorityclass'),
('PresentMon','https://github.com/GameTechDev/PresentMon'),
('Autoruns official','https://learn.microsoft.com/sysinternals/downloads/autoruns'),
('Sysinternals license FAQ','https://learn.microsoft.com/sysinternals/license-faq'),
('LibreHardwareMonitor MPL-2.0','https://github.com/LibreHardwareMonitor/LibreHardwareMonitor'),
('Windows vulnerable driver block rules','https://learn.microsoft.com/en-us/windows/security/threat-protection/windows-defender-application-control/microsoft-recommended-driver-block-rules'),
('SystemParametersInfo','https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-systemparametersinfoa'),
('Windows windowed games','https://support.microsoft.com/en-us/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11'),
('Network adapter tuning caveats','https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics'),
]
for i,(name,url) in enumerate(urls,162):sources[f'S{i}']={'name':name,'url':url,'review':'curadoria oficial candidata 18/12/2026; revalidar API/licença no release'}
write('sources.json',sources)
ac=rows('acceptance.csv')
cases=[
('F31','Detectar adaptadores, GUID/LUID/ifIndex, família, rota, DNS efetivo e modo; N/D bloqueia mutação'),
('F31','Presets mesmos provedores/propósitos por família; validar IP, catálogo e fontes; sem misturar filtros'),
('F31','DNS direto sem alteração, mesmo corpus/transporte, fonte/rota comprovada, sem confundir ping ICMP'),
('F31','Amostras por endereço, mediana, p95, taxa resposta; insuficiência/timeout/filtragem corretamente relatados'),
('F31','IPv4/IPv6 independentes; DoH identificado de fato e sem downgrade'),
('F31','VPN/MDM/NRPT/domain/remote/captive/virtual incompatível bloqueia alteração sem contorno'),
('F31','Prévia individual, UAC negado não muta, snapshot modo original e duas famílias'),
('F31','Apply por GUID e família, readback de ambas; sem alterações em outros adaptadores'),
('F31','Falha conectividade → CAS reversão próprio delta; conflito externo não sobrescreve'),
('F31','Restore DHCP/estático e ordem exata; crash/hotplug/reboot/ifIndex reutilizado'),
('F31','Flush isolado com consentimento; sem release/renew, reset Winsock/TCP/MTU/registry global'),
('F31','Ping/jitter/perda e DNS distintos; privacidade, egress, timeouts; sem promessa FPS ou RTT do jogo'),
('F32','Discovery jogos instalado por fontes locais autorizadas, dedup, parser limitado e sem full scan'),
('F32','Identidade do executável real, PID/creation time/SID/handle; launcher Java/anticheat não confundidos'),
('F32','Perfis por instalação com checkbox/status e prévia; regra salva != ação aplicada'),
('F32','Processo protegido/anti-cheat/incompatível: observação e bloqueio, sem injeção/IFEO/elevação forçada'),
('F32','Prioridade Normal/AboveNormal alvo e BelowNormal fundo autorizado; High/Realtime proibidos'),
('F32','Readback/reversão CAS e conflito/fechamento/pause/reboot; PID reutilizado não alterado'),
('F32','Gaming+live preserva encoder/áudio/voz/qualidade; thresholds com hysteresis e cooldown'),
('F32','Controles gráficos, mouse/teclado/HD/SSD só API comprovada, preserve acessibilidade, nenhum driver inseguro'),
('F32','A/B/C/D 5 pares, FPS médio, 1% lows, p95/p99, stutter, stream e overhead reais'),
('F31/F32','Regressão AC01–152, novo menu e quatro temas, jogos/live não disparar scans DNS/repair pesados'),
('F31/F32','Auditoria licença/SBOM, nenhuma inclusão do RAR/BAT/exe/dll/sys; IPC tipado, logs, segurança preservada'),
('F31/F32','Build Release, testes autorizados, upgrade e release evidência; sem aprovar por contratos sintéticos')]
for i,(area,crit) in enumerate(cases,153):ac.append(dict(id=f'AC{i}',area=area,criterion=crit,status='NOT_RUN',evidence=''))
save('acceptance.csv',ac)
a=j('actions.json')
def add(id,m,r,src,ac,desc,rollback='none'):
 a['actions'].append(dict(id=id,module=m,risk=r,mode='read_only' if r=='R0' else 'candidate',source_ids=[f'S{x}' for x in src],ac_ids=[f'AC{x}' for x in ac],rollback=rollback,description=desc,approved=False,automatic=False,prerequisites=['capability','scope','policy','identity','resource_preflight','consent_if_required','evidence'],verification='required'))
add('network.adapters.inspect','F31','R0',[164,167],[153,158],'Inventário interface/rota/família/policy')
add('network.dns.benchmark','F31','R0',[163,169,172,173,174],[154,155,156,157,164],'Teste DNS manual, sem mudança')
add('network.dns.preview','F31','R0',[164,165,166,167,168],[153,158,159],'Plano DNS e snapshot/restaurabilidade')
add('network.dns.apply','F31','R2',[164,165,166,168],[158,159,160,161,162],'Aplicação por interface/família após confirmação','compare_and_swap')
add('network.dns.restore','F31','R2',[164,165,168],[161,162],'Restaurar modo original exatamente','compare_and_swap')
add('network.dns.automatic','F31','R2',[164,165,166,168],[158,159,160,161,162],'Restaurar DNS automático separado','compare_and_swap')
add('network.dns.flush','F31','R2',[170],[163],'Flush exclusivamente, sem DHCP reset')
add('network.diagnostics','F31','R0',[167,169,183],[153,164],'Diagnóstico autorizado e limitado')
add('gaming.library.inspect','F32','R0',[175,176],[165,166],'Descobrir e validar executável instalado')
add('gaming.game.profile.preview','F32','R0',[175,176],[166,167,168,169,170,171],'Prévia e associação a regras existentes')
add('gaming.game.profile.save','F32','R1',[175],[167,168,170],'Salvar seleção de regras locais, não aplicar mutação de jogo','compare_and_swap')
add('gaming.game.session.inspect','F32','R0',[175,176],[166,168,171,173],'Observar sessão e evidência, acionar engine anterior apenas se permitido')
write('actions.json',a)
n=j('navigation.json');n['version']='5.1.1-spec'
n['primary'].insert(4,{'title':'Rede','modules':['F31']})
next(x for x in n['primary'] if x['title']=='Gaming')['modules'].append('F32')
n['regions'][1]['areas'].append('Rede');n['gaming_children'].insert(0,'Jogos')
n['network_children']=['Visão geral','DNS','Diagnóstico','Histórico'];n['icons']['Rede']='network';n['quick_actions'].extend(['Analisar rede','Biblioteca de jogos'])
write('navigation.json',n)
b=j('background_policy.json');b['never_reapply'] += [x['id'] for x in a['actions'][94:]];write('background_policy.json',b)
f=j('flow_contract.json');f['rules']+=['DNS explicit adapter/family consent no game/live/boot/one-click','game library profile references existing gaming rules, no IFEO, permission bypass or High/Realtime','profile saved is not action applied'];write('flow_contract.json',f)
write('network_policy.json',dict(required=['identity_guid_luid','family','mode_snapshot','both_families_readback','policy_clear','approved_scope','uac_if_needed','journal','connectivity_readback','cas_rollback'],auto_select=False,auto_apply=False,auto_boot=False,auto_game=False,all_adapters=False,mix_providers=False,change_doh=False,benchmark=dict(min_samples_per_address=12,min_response_rate=.95,cache_client=False,rank=['response_rate_eligible','p95','median'],max_concurrency=2),deny=['vpn','managed','unknown_policy','captive','remote_risk','game','live','virtual_unsupported','unknown_mode','route_ambiguous'],no_tcp_global=True,no_release_renew=True))
write('dns_presets.json',dict(status='candidates_check_release',sources=['S172','S173','S174'],presets=[
dict(id='cloudflare_standard',provider='Cloudflare',purpose='standard',ipv4=['1.1.1.1','1.0.0.1'],ipv6=['2606:4700:4700::1111','2606:4700:4700::1001'],source='S172'),
dict(id='google_public',provider='Google',purpose='standard',ipv4=['8.8.8.8','8.8.4.4'],ipv6=['2001:4860:4860::8888','2001:4860:4860::8844'],source='S173'),
dict(id='quad9_secure',provider='Quad9',purpose='threat_filter',ipv4=['9.9.9.9','149.112.112.112'],ipv6=['2620:fe::fe','2620:fe::9'],source='S174')]))
write('games_policy.json',dict(discovery=['supported_local_metadata','manual_verified_executable'],auto_profile_default=False,execution_engine='gaming.rules.apply',allow_target=['Normal','AboveNormal'],allow_background=['Normal','BelowNormal'],no_ifeo=True,no_injection=True,no_anticheat_mutation=True,no_protected_process=True,no_kernel_driver=True,no_global_dns_or_power=True,proof=['identity','consent','capability','baseline','readback','cas_restore','benchmark','quality_live'],unknown='observe_only'))
cl=rows('release_closure.csv')
cl.append(dict(scope='AC153–176 Rede/Jogos',status='BLOCKED',required='Windows DNS dual-stack restore matrix, game/anti-cheat compatibility, paired live benchmark, C# audit and release evidence'))
save('release_closure.csv',cl)
print('counts',len(a['actions']),len(ac),len(sources))
