# Critérios de aceitação — IGNITE 3.1
Todos os 76 AC estão NOT_RUN; CSV é fonte estruturada.

| ID | Área | Critério |
|---|---|---|
| AC01 | Inventário | Detectar build/edição/arquitetura e conta; falha produz unknown, não autorização. |
| AC02 | Métricas | Comparar CPU/RAM com fonte Windows em janela equivalente; tolerância definida e registrada antes; sensor ausente N/D. |
| AC03 | Energia | Troca de plano suportado só após aprovação; restaura GUID anterior sem sobrescrever mudança externa. |
| AC04 | Hardware | Sem escrita de voltagem/clock/fan/firmware; provider ausente ou bloqueado fica N/D. |
| AC05 | Memória | Standby não dispara purge; pressão real gera diagnóstico; pagefile intacto. |
| AC06 | Processos | PID reutilizado rejeitado; fechamento gracioso de app escolhido; app com dados não salvos preservado ou solicita confirmação. |
| AC07 | Startup | Origem e escopo identificados; item protegido bloqueado; reversão preserva estado anterior. |
| AC08 | Debloat | Pacote protegido/dependência desconhecida bloqueados; prévia de escopo e confirmação por item. |
| AC09 | Serviços | Dependência ausente/desconhecida bloqueia; serviços críticos intactos; nenhuma escrita inicial sem homologação. |
| AC10 | Privacidade | Política gerenciada respeitada; opções por edição; não desativar segurança ou auditoria. |
| AC11 | Registro | Tipos e valor ausente preservados; HKCU/SID e 32/64-bit corretos; chave não allowlisted bloqueada; nenhuma mudança de auditoria. |
| AC12 | Limpeza | Prévia, confirmação, arquivo em uso ignorado; junction/symlink e troca de identidade rejeitados; dados pessoais intactos. |
| AC13 | Apps | Identidade/escopo verificados; desinstalador oficial; Edge indisponível quando não suportado; WebView2 preservado. |
| AC14 | Gaming | Perfil opt-in; conflito suspende escrita; recuperação após jogo/crash sem atropelar alteração externa. |
| AC15 | Latência | Captura explícita limitada e cancelável quando possível; DPC/ISR não vendidos como input lag. |
| AC16 | Benchmark | Método e dados brutos reproduzíveis; sem dados fictícios; variabilidade/inconclusão exibidas. |
| AC17 | Diagnóstico | Logs sanitizados; falhas de provider não derrubam app; nenhuma remoção de logs de segurança. |
| AC18 | Recovery | Journal persiste antes de mutação; interrupção/erro parcial recuperáveis; irreversível identificado. |
| AC19 | Privilégios | UI não elevada; UAC cancelado sem mudança; broker rejeita ID inválido, replay, payload arbitrário e origem indevida. |
| AC20 | UX | Todos os 20 módulos e vistas auxiliares navegáveis, teclado/leitor de tela/DPI; animações respeitam preferência, som opt-in. |
| AC21 | Compatibilidade | Capability gating por build/edição/RID/hardware/política; sem ação quando desconhecido. |
| AC22 | Performance | Medir overhead com protocolo; registrar metas não atingidas e regressões. |
| AC23 | Dependências | Versões/commits, licenças, SBOM, vulnerabilidades, hashes e avisos revisados. |
| AC24 | Instalador | Instala/atualiza/desinstala em VM limpa; assinatura quando pública; hash e logs. |
| AC25 | Privacidade local | Offline por padrão, retenção, export redigido, nenhuma coleta própria sem opt-in. |
| AC26 | Integridade | Falha de energia simulada, DB corrompido, disco cheio, sleep/resume e operação concorrente falham de modo seguro. |
| AC27 | Distribuição | Matriz por plataforma e ação publicada; limitações honestas; nome/licenças/requisitos legais revisados. |
| AC28 | Anti-cheat | Sem injeção/acesso à memória de jogo; testar captura/monitoramento em cenário permitido e registrar incompatibilidades. |
| AC29 | Navegação | Nove guias principais e rodapé; 20 módulos acessíveis, pesquisa, teclado e teste de tarefas. |
| AC30 | Carga simultânea | Identidade de processo e alinhamento temporal; concorrência desconhecida não vira causa comprovada. |
| AC31 | Captura | Schema/versão e swapchain validados; perda ETW, dados faltantes e acesso negado ficam inconclusivos. |
| AC32 | Benchmark | A/B/C/D com qualidade de carga secundária, mediana pareada e coorte; sem FPS fabricado. |
| AC33 | Overhead | Medir IGNITE ativo/passivo e confirmar metas ou registrar regressão. |
| AC34 | Conflitos | Quick CPU/ISLC e mudanças externas; não disputar propriedade; recuperação após crash. |
| AC35 | Driver-free | Setup sem driver de kernel próprio ou de monitoramento; sensores incompatíveis N/D; políticas de segurança intactas. Atualizações oficiais de dispositivo somente em F19. |
| AC36 | Assinatura | Verificar assinatura de artefatos, identidade, timestamp e hash; sem certificado público, bloqueado. |
| AC37 | Instalação | VM limpa com segurança ativa e download representativo; instalar, atualizar e remover; WACK aplicável. |
| AC38 | Supply chain | Lockfiles, SBOM, licenças, assinatura nativa e auditoria transitiva sem impeditivos. |
| AC39 | Auditoria independente | Revisão do código final por arquivo, testes adversariais, correções e evidências, sem alta/crítica aberta. |
| AC40 | Release | AC por escopo e hardware, relatório honesto e assinatura; bloqueio se evidência ausente. |
| AC41 | Topologia CPU | Contar núcleos físicos, IDs lógicos por grupo, SMT e NUMA; P/E somente com prova e classe conhecida; >64 e topologia variável. |
| AC42 | Core parking | Consultar Parked real por CPU set; distinguir estacionado, não estacionado ocioso, ocupado e desconhecido; somas coerentes; não inferir por uso. |
| AC43 | Plano e parking | Duplicar plano suportado, preservar AC/DC e OEM; teste A/B, bateria/temperatura, concorrência e rollback compare-and-swap; sem escrita se incerto. |
| AC44 | Debloat inventário | Exibir escopo atual/usuários provisionamento, recursos/capacidades, startup, tarefas e serviços contextuais; N/D quando indisponível. |
| AC45 | Debloat seleção | Checklist individual e selecionar todos elegíveis por categoria; exclusões, escopo e prévia; nenhuma seleção de protegido. |
| AC46 | Debloat execução | Somente handlers documentados e allowlisted; sem ações remotas, sem pacotes protegidos/serviço crítico; verificação, interrupção e irreversibilidade explícita. |
| AC47 | Debloat dependências | Validar suporte de reinstalação, dependentes, uso ativo e escopo; nenhuma remoção global por padrão; erro parcial e recuperação testados. |
| AC48 | Driver inventory | Mapear instância PnP, hardware/compatible IDs, classe, INF, fabricante, versão/data, estado e fonte; separar dispositivos e pacotes. |
| AC49 | Driver scan | Ofertas oficiais WUA por política; mapear hardware ID e ambiguidades; status sem oferta≠última versão; offline/gerenciado/cancelado. |
| AC50 | Driver trust | Sem downloads externos automáticos, signatures/policy e rank OS; rejeitar incompatível, sem assinatura/firmware/BIOS e pacote incerto. |
| AC51 | Driver update | Fluxo oficial selecionado, consentimento específico, uma operação por vez, sem jogo ativo; confirmar reinício; pós-verificação, não forçar instalação. |
| AC52 | Driver recovery | Exportar quando suportado, manifest/hashes e limite da restauração; detectar apagão/restart; oferecer recuperação oficial sem prometer reversão universal. |
| AC53 | Tuning capability | Identificar vendor, modelo e suporte oficial; N/D e ferramenta oficial externa; nenhum slider fictício, nem detecção por nome apenas. |
| AC54 | Tuning safety | Nenhuma escrita de frequência/voltagem/fan/firmware/MSR no release inicial; teste negativo para tentativa de acesso; jogo/anti-cheat intacto. |
| AC55 | One-click cycle | Análise/plano/consentimento/execução/verificação/resultado; progresso por unidades reais e indeterminado se necessário; sem 100% fictício. |
| AC56 | Identidade | IGNITE, nove guias, quatro temas, AC70–71 e core parking exclusivamente em CPU; sem regressão. |
| AC57 | Atalhos separados | Chegar a Debloat, Drivers, CPU/energia, processos, limpeza e tuning diretamente; não executar ao navegar; cada ação real ou indisponível com razão. |
| AC58 | Qualidade de métricas | Amostragem monotônica, sensor ausente N/D; idade/fonte de dados, atualização de driver sem alegar latest; sem métricas demo em produção. |
| AC59 | Migração | Preservar código/IDs e dados/ACL de journal; backup/commit, migração idempotente e undo; renomear branding/artefatos sem alterar publisher ficticiamente. |
| AC60 | Auditoria expandida | Auditoria AC01–AC76, código real, imagens, regressões e evidências; bloquear publicação se pendente. |
| AC61 | CPU/navegação | Guia CPU direta; estacionamento página própria; mapa e controles excluídos do Início; teclado e DPI. |
| AC62 | Processos | Snapshot total de instâncias observadas, PID+StartTime e delta CPU em janela monotônica; contar CPU observada separado de N/D e total. Comparar Task Manager em janela equivalente. |
| AC63 | Energia | Máximo desempenho CA: clonar plano suportado; mínimo/máximo 100 e EPP 0 somente suportados, boost de fábrica quando permitido; prévia, DC intacto e sem alterar limites físicos. |
| AC64 | Estacionamento | CPMinCores 100 só opção explícita na aba Estacionamento; CPMaxCores, classe, NUMA, min≤max, conflito e rollback compare-and-swap. |
| AC65 | Energia/limites | Bloquear CA máxima se DC, gerenciado, limites/temperatura desconhecidos conforme matriz, Modern Standby incompatível, erro ou conflito; sem override OEM; A/B e restauração. |
| AC66 | Drivers ausentes | Presentes e CM_PROB 28/1 com DN_HAS_PROBLEM e status válido; distinguir outro erro/desativado/desconectado/unknown; listar offline sem inventar oferta. |
| AC67 | Drivers resolução | Ofertas WUA oficiais por hardware ID/instância inequívoca, rank OS, política e confiança; ausente com/sem oferta; pós-verificar estado. |
| AC68 | Debloat checklist | Seleção individual/categoria/todos elegíveis, exclusões manuais, plano imutável; inventário novo invalida plano, R2 individual. |
| AC69 | Aplicativos | Guia direta; Win32/MSI/WinGet/AppX por identidade comprovada, Edge somente oficial; WebView2 protegido; ausência verificada pós-uninstall, não remoção de atalho. |
| AC70 | Temas | Roxo, escuro neutro, claro neutro, contraste P&B; troca dinâmica e persistência; texto ≥4,5:1, controles ≥3:1, on_primary. |
| AC71 | Acessibilidade | OS high contrast prevalece SystemParameters/SystemColors; foco, texto/ícones e relevo estático, reduced motion, DPI 100–200%, teclado/Narrator. |
| AC72 | Compilação | Compilar solução real .NET SDK fixado Release, testes e logs; referências não substituem app, Windows runner e smoke UI. |
| AC73 | Windows real | VM limpa, upgrade/uninstall/recovery, Windows 11 físico, edição/build/RID; sem alteração privilegiada no host de desenvolvimento. |
| AC74 | Hardware/drivers | Caso driver ausente fixture e hardware isolado autorizado, oferta e pós-verificação, Intel/AMD/GPU/OEM/AC/DC; não provocar falha em driver funcional. |
| AC75 | Benchmark | Comparação pareada Valorant e jogo GPU-bound com/sem live, ≥5 pares, FPS/1% low/P99 e overhead, qualidade stream; sem dado inventado. |
| AC76 | Auditoria final | Revisão independente por diff/arquivo, segurança, dependências, assinatura, testes negativos e evidência por commit; corrigir e retestar. |
