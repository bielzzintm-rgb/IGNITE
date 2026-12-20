# Plano de testes executáveis pelo agente no Windows
**Estado: todos os testes do produto NÃO EXECUTADOS.** AC = critérios de aceitação (interpretação adotada). Cada execução gera evidência com ID, commit, build/edição/arquitetura, hardware, comando, UTC, exit code, log, resultado e issue. Não preencher PASS sem evidência.

## Pirâmide
Unit: planner, schema, risk, gating, diff, rollback compare-and-swap, contadores, estados, IPC validation, parsing, localização. Integração: adapters read-only em Windows; ações em VM descartável com snapshot. UI: teclado, DPI, tema, reduced motion, N/D, falha/UAC cancelado. E2E: instalação, análise, plano, aplicação por ação homologada, recuperação, restart, desinstalação. Performance: protocolo A/B. Security: mensagens malformadas/oversize/replay, caminhos junction, troca de arquivo, permissões, assinatura e dependências; sem testar contra máquinas alheias.

## Execução de referência (somente após código existir)
`dotnet restore --locked-mode`, `dotnet build -c Release --no-restore`, `dotnet test -c Release --no-build --logger trx` em runner Windows. O primeiro restore gera lock antes de utilizar locked mode. Rodar testes de integração/mutação somente com guard explícito de VM e snapshot; CI padrão read-only. Usar test doubles para providers ausentes e testes de falhas. Compilar cada RID separadamente; testar instalador em VM limpa. Nenhum comando acima foi executado neste ambiente.

## Gate
Todos AC obrigatórios do escopo anunciado passam, zero issue crítico/alto aberto em segurança, zero regressão impeditiva, restauração validada quando prometida, documentação de limitações publicada. Features não homologadas indisponíveis. Auditor diferente do implementador revisa diffs e evidências; não declarar garantia absoluta. Ver `10_ACCEPTANCE.md` e `catalog/acceptance.csv`.

## Revisão 2.0
AC29–AC40 acrescentados; executar testes de navegação, concorrência, qualidade do frame, overhead, driver-free, assinatura, licença e auditoria. Testar usuário comum e administração sob demanda em VM; máquina física somente com consentimento. Benchmark A/B/C/D conforme docs/15 e 07. Testar falha de assinatura/SDK indisponível; bloquear release, não reduzir proteção.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

Testes adicionais AC41–AC76 por módulo e evidência; usar fixtures de topologia e matching de driver. Testes de mutação e recuperação em VM aprovada e hardware autorizado. Atualizar catálogo status somente após evidência; publicação bloqueada se falha impeditiva. Avaliar custo de driver scan/ETW em background e cancelar quando possível.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
