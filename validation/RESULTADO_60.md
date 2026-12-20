# IGNITE 6.0 — relatório de auditoria e validação
Data 19/12/2026 | Escopo: especificação consolidada, anexos estáticos, contratos Python e protótipos. Não é o software real.
## Achados e correções precisas
| Prioridade | Achado | Correção 6.0 | Gate |
|---|---|---|---|
| P0 | Debloat print mostra zero elegíveis, caixas aparentemente indisponíveis; pode ser bloqueio legítimo, falta ampliar inventário | SCM completo, seleção bidirecional, estados/causas claros, candidato homologado, zero ainda válido, não reativar Disabled | AC213–224 |
| P0 | CPU print 3,60 GHz igual à base; plano aplicado não comprova boost | comparação de planos Quick CPU, diagnosticar modo turbo/capacidade/limites, fonte e clocks efetivos, ajuste nativo | AC230–234 |
| P0 | Drivers continuam WUA segundo relato; app não auditado | catálogo independente principal, WUA separado explícito, trace zero fallback, feed real condicionado | AC239–243 |
| P1 | termos SHA/R0/R1/CAS/CP02 assustam e resize corta controles | linguagem simples, detalhes técnicos, WPF Grid/Wrap/Scroll, compacto, progress real | AC225–229 |
| P1 | ajuste registro de agrupamento reduz processos mas pode perder isolamento | leitura em produção; teste experimental fora do app somente lab autorizado | AC235–236 |
| P1 | hibernação off remove recursos de energia, não prova FPS | ação separada com impacto, prévia e restauração | AC237–238 |
| P0 | fontes anexas desconhecidas: SFX cifrado, PS1 antigo, vídeos inacessíveis | auditoria independente estática 22 grupos, 15 entradas cifradas, 50 AppX e 26 preservação/7 conflitos; não executar, fila de leitura | AC222, 244–245 |
## Execução
Regressão integral 5.5: 152 avaliações sintéticas anteriores (inclui 5.1.1/5.1/4.0); 44 testes sintéticos novos = 196. Testes de seleção, gating, CAS, no-WUA, boost, hibernação e progresso. Validador estático verifica 127 IDs únicos (117 anteriores preservados por ID, 10 novos; 8 descrições antigas ampliadas), 245 AC (212 integralmente preservados + 33 novos), 233 fontes catalogadas (+ fontes nos dossiês), 30 hints de inventário, 32 módulos e 11 áreas + Configurações. Todas ações approved:false/AC NOT_RUN. 7 telas novas + atlas abertas e revisadas visualmente. Nenhuma captura de app compilado. Três prints fornecidos como evidência. Baseline 5.5 reconstruído por SHA256 e runner antigo executado; a revisão 5.5 separada incluída. Um PS1 de evidência de release herdado do próprio kit 3.1 permanece histórico; nenhum executável ou script anexado desconhecido foi incluído. 
A auditoria utilizou 3 agentes de curadoria: anexos, vídeos/registro/CPU e drivers. Relatórios 16–18, ver arquivos de inventário e fontes. Não se trata de auditoria de código final ou atestado de segurança.
## Notas de prontidão da especificação (subjetivas)
Arquitetura 9/10; Debloat 9/10 design (homologação ainda 0 evidências reais); UX 9/10 protótipo; CPU 8/10 diagnóstico (frequência efetiva real pendente); drivers 7/10 (feed e curadoria/publicação real pendentes); evidência anexos 6/10 (Pack Lite cifrado e videos sem transcrição); efetividade do executável: N/A. Não usar notas como homologação.
## Bloqueios reais e ações
- Fonte real, C# build/installer/Windows, hardware, benchmarks e auditoria código: BLOCKED; Antigravity deve abrir repo, compilar, testar, corrigir e retestar antes de release.
- Catálogo drivers: URL/publisher/chave privada fora do cliente; chave pública real, licença/origem, pacotes físicos e teste sem WUA: BLOCKED. Não inventar servidor. 
- Pack Lite: 15 entradas ZIP cifradas; solicitar senha autorizada ou quatro scripts em texto (win.bat, Win10.ps1, Win10.psm1, CompactOS.cmd). Não executar, não tentar quebrar senha. 
- Vídeos: sete IDs pesquisados, conteúdo não confirmado; solicitar transcrições/arquivos autorizados ou revisar no ambiente Antigravity; não atribuir ações inexistentes.
- SvcHost escrita em produção excluída por decisão de segurança/isolamento; hibernação opção candidata com confirmação.
- Nenhuma validação de ganhos FPS, certificação, feed ativo, estabilidade ou clock real feita aqui. 
Reproduzir com Python 3 + Pillow: python validation/run_60.py. 
