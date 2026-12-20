# Gate de execução e auditoria — 6.0
Migrar repo existente real (5.5 ou detectar real). 6.0 incorpora ZIP 5.5 e revisão separada do prompt. Todas ações não aprovadas. Evidências anexos estáticas, não execute Pack Lite, PS1, scripts vídeos nem binários. Vídeos não confirmados: obter transcrição autorizada antes de integrar qualquer ação.
## Ordem
P0 repo/diff real, reproduzir bug (UI Automation, WUA trace, power plan GUID). Corrigir linguagem, responsividade, assincronia/status seleção. P0 Debloat inventário, elegibilidade, binding, journal. P0 CPU base/boost, comparação Quick CPU em leitura e teste nativo. P0 drivers default independente, trace, publisher real e piloto físico; WUA opção avançada explícita, sem fallback. P1 sistema hibernação R2 e SvcHost leitura. Preservar saúde, DNS, perfil gaming/live, HUD, atualizações e recovery.
## Critérios
AC01–245, novos 213–245, UX-PROGRESS/DEB-SAFE/TOOL da revisão 5.5 e DR6-01–08 no doc 18. Rastrear commit/arquivo/linha, teste, data, OS/hardware/estado real. Revisar handlers, binding, dependência, SDK, privilégio, caminho, assinatura, rollback e UI. Benchmark pareado 3 repetições CPU/GPU, clock efetivo, consumo próprio, FPS avg/1% low/p95/p99 frametime, encoder dropped frames, resposta UI. Ryzen 5 5500 prioritário, 2600, AMD/Intel/laptop DC quando possível. VM/PC autorizado; sem alterar produção sem consentimento.
## Release blockers
- Compilar C# Release no repo real, runner Windows, installer/EXE, clean/upgrade/uninstall, assinatura digital real; sem mock.
- Feed independente: publisher, URLs e chave pública real, pacote oficial homologado; prova física sem WUA. Sem infra BLOCKED, sem substituir por WUA ou falso atualizado. App update separado.
- Testes integridade, compatibilidade, latência e DPI, hardware e jogos; auditoria separada por agentes reais ou rodada independente. Classificar P0/P1/P2, corrigir/retestar P0/P1.
- Cobrir versões anteriores, fontes, SBOM/licenças e logs. Não homologar app por teste Python.
## Ferramentas
Manter skills/plugins da revisão 5.5: procedência/licença/versão, Gemini execução por fase, Claude se disponível auditoria, agentes reais e checkpoints. Atualizar ignite-release-gate para AC245 no repo. Nunca declarar ferramenta instalada sem teste.
