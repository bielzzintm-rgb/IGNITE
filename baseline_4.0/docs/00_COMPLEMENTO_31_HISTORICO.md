# IGNITE 3.1 — 34 | Ordem de execução: migração C#, homologação e fechamento de release

**Destinatário:** Antigravity / engenheiro líder e agente auditor. **Natureza:** complemento obrigatório do kit 3.1, não substitui seus 76 critérios de aceitação ou 20 módulos nem altera a identidade visual. Esta ordem não declara testes previamente executados. Execute as tarefas de implementação efetivamente, com logs e evidências; não entregue apenas plano ou parecer.

## 1. Inicialização e uso de modelos

1. Abra o repositório de código-fonte real do IGNITE (antigo NEXCORE) e o ZIP 3.1 já extraído; leia AGENTS.md, MASTER_PROMPT_IGNITE.md, docs/02, 03, 05, 08, 09, 16–20, 21, 27–33, acceptance.csv e release_closure.csv. Indexe o restante do kit conforme o prompt principal, preservando todos os requisitos.
2. Faça diagnóstico do ambiente: OS/build, arquitetura, Git, SDK via `dotnet --info`, Windows SDK, runner, VM/snapshot, ferramentas de teste e disponibilidade de hardware. Não instalar software ou alterar configurações do host sem autorização. Não execute EXE antigo desconhecido. Se não houver fonte, solicite a pasta/repo; se já houver fonte C#, preserve-a.
3. Gemini disponível: leitura integral, curadoria, plano e matriz requisito → código → teste. Claude disponível: migração e implementação C# de módulos/Win32/IPC/rollback. Modelo econômico: tarefas delimitadas, execução e resumos de logs; revisor diferente do implementador (outra família quando disponível). Se não houver delegação/troca de modelo, registrar HANDOFF e solicitar ao usuário a troca na sessão pertinente. Não inventar agentes ou presumir cotas. Faça checkpoints por fase, leia só diffs/arquivos relevantes e preserve íntegros os logs.
4. Crie branch/backup de versão existente, registre commit e `reports/PRE_IMPLEMENTATION_AUDIT.md`. Não apagar fontes, dados ou históricos. Execute etapas desbloqueadas; quando uma etapa requer autorização/ambiente ausente, registrar BLOCKED, indicar exatamente o que o usuário precisa fornecer e continuar tarefas independentes.

## 2. AC72 — Migrar para C# e compilar o aplicativo real

### Arquitetura alvo obrigatória

- C# + .NET 10 LTS com SDK fixado em global.json (patch suportado e instalado), WPF/XAML, MVVM. UI nativa, leve; não adicionar Electron/Chromium, mesmo se a versão anterior usava JS/TS ou Electron. Preserve a lógica e os recursos já existentes, não o runtime antigo.
- Se já houver solução .NET WPF, adaptar incrementalmente sem reescrever por capricho. Se houver Electron/React/outro framework, levantar rotas, viewmodels, handlers, medições, persistência, IPC e testes; migrar por módulo F01–F20; validar paridade, layout e os 76 AC; só retirar dependências antigas após revisão e aceite. Manter branch de recuperação.
- Separar UI (usuário padrão), Core (regras/contratos), Windows (adapters nativos), Broker (operações administrativas tipadas, autorização, journal/rollback, com o menor privilégio necessário), Infrastructure e testes. Nomes são sugestão, adaptar estrutura existente. Sem shell administrativo arbitrário, scripts remotos e driver kernel próprio; não elevar toda a UI.
- Exemplo mínimo do projeto de interface: SDK Microsoft.NET.Sdk, TargetFramework net10.0-windows, UseWPF true, OutputType WinExe, Nullable enable, ImplicitUsings enable. Definir versão mínima Windows realmente suportada conforme matriz docs/05; não fingir compatibilidade universal. Evitar trimming/AOT/single-file até compatibilidade WPF, interop, broker e plugins demonstrada. Preservar quatro temas, IDs de módulos, animações leves e recuperação.
- Desejável: analyzers, lockfiles, testes xUnit/NUnit/MSTest conforme projeto, versões NuGet fixadas/revisadas, repositório com Git status conhecido. Auditar MSBuild targets, scripts e testes antes de executá-los em runner isolado. Usar API nativa/documentada, SafeHandle e código seguro de interop; tratar E_ACCESSDENIED, timeouts, P/Invoke, buffers, compatibilidade e erros de hardware.

### Build, testes e publicação de candidato local (Windows autorizado)

Os caminhos abaixo são exemplos, identificar os reais. Registrar comandos, stdout/stderr, exit code e hashes em evidence/<commit>/, não usar atalhos que ignorem erros.

1. Verificar `dotnet --info` e SDK fixado. Se lockfile ausente, gerar/revisar dependências e fixar antes de executar restore locked. Não baixar SDK ou ferramentas de fonte não oficial.
2. Compilar/testar os dois projetos de referência em `reference/` do kit: são contratos, não app final.
3. Executar na solução real:
   - `dotnet restore <solucao.sln> --locked-mode`
   - `dotnet build <solucao.sln> -c Release --no-restore -warnaserror`
   - `dotnet test <solucao.sln> -c Release --no-build --no-restore --filter "<filtro de testes read-only revisado e existente>" --logger trx --results-directory <evidence/trx>`
   - Verificar total de testes descobertos/executados, falhas e skip com razão. Zero testes, filtro vazio/incorreto ou código diferente do commit invalidam evidência. Testes mutadores apenas em VM aprovada e reversível, etapa própria.
4. Aproveitar o wrapper original do kit, em PowerShell, ajustando paths e filtro reais: `& "<kit>/scripts/Invoke-ReleaseEvidence.ps1" -Solution "<solucao.sln>" -EvidenceDirectory "<evidence>" -ReadOnlyTestFilter "TestCategory=ReadOnly" -ReviewedSourceAndIsolatedRunner`. Esse filtro é exemplo; trocar pelo real, não marcar a confirmação se revisão/isolamento não ocorreu.
5. Restaurar RID win-x64 e dependências runtime com lockfile revisado; publicar primeira build de teste self-contained em pasta dedicada:
   - `dotnet restore <projeto.Wpf.csproj> -r win-x64 --locked-mode`
   - `dotnet publish <projeto.Wpf.csproj> -c Release -r win-x64 --self-contained true --no-restore -o <artifacts/candidate/win-x64>`
   Ajustar se a solução exigir RID/plataforma MSBuild e publicar componentes do broker separadamente quando necessário. Não usar publish para ocultar falha da solução Release. Verificar IGNITE.exe, DLLs, manifesto, assets, broker, versão, arquitetura e SHA-256. Saída self-contained pode ser pasta; não distribuir só o EXE se depende dos demais arquivos.
6. Smoke test WPF em Windows limpo real: abre como usuário padrão sem administrador, dashboard com métricas reais/indisponibilidade, navegação, quatro temas, compatibilidade e recuperação. Isso é candidato, não entrega aprovada. AC72 somente PASS quando requisitos e logs estiverem completos.

## 3. AC73 — Testes reais no Windows

Teste em VM Windows autorizada, limpa e com snapshot prévio; complemente em máquina física autorizada. Use a matriz de compatibilidade do kit (builds Windows declaradas, x64, privilégios, OEM, GPO, recursos). ARM64 só anunciado após evidência própria. Nenhuma alteração de sistema no PC de desenvolvimento.

- Instalação padrão, upgrade do app existente, desinstalação, reinicialização, ausência de dependências e recuperação após encerramento abrupto. Instalar candidato/artefato com identificação clara; verificar assinatura quando aplicável.
- UAC negado, usuário padrão, administrador, dados indisponíveis, offline, política corporativa, conflitos de outros otimizadores, múltiplas instâncias e falhas de rede/operação. Controles de CPU, estacionamento, energia, debloat e aplicativos: prévia, consentimento, journal, aplicação por item homologado, releitura e rollback real quando suportado.
- Navegar pelas nove guias e Configurações, 20 módulos, quatro temas, foco/teclado, DPI 100–200%, leitores de tela, redução de movimento, loader/cancelamento, baixo overhead, sem valores fictícios.
- Executar e preencher todos os AC01–AC71 aplicáveis com log, teste, estado e evidência. Nunca alterar critério para esconder falha; sem PASS para teste omitido.
- Evidências: OS/build/RID, ID VM/snapshot, commit/versão, logs de teste, capturas UI, resultado antes/depois, erros e rollback. Sem Windows/VM/física autorizada: BLOCKED por escopo, não simule.

## 4. AC74 — Homologação funcional de drivers e hardware

Homologação aqui é validação de compatibilidade do IGNITE e de suas operações por hardware; não confundir com certificação oficial Microsoft de driver nem assinatura de código. IGNITE não cria driver de kernel. Não modificar driver funcional no PC principal para fabricar falha.

- Matriz real: CPU Intel/AMD; GPU Intel/AMD/NVIDIA conforme disponibilidade; desktop/notebook, alimentação CA/DC, Windows/build, OEM/política e modelo anonimizados; memória, hardware e sensores compatíveis. Hardware não testado = somente modo de leitura/recurso indisponível, não presumir.
- Drivers: fixtures de PnP código 28, 1, outros problemas e desconhecidos; confirmar no Gerenciador/PnP oficial em Windows autorizado. Oferta Windows Update/OEM é separada de ausência; validar IDs, origem oficial, assinatura, política, arquitetura, instalação individual apenas em hardware isolado não crítico, autorização, reinício e releitura pós-install; rollback quando suportado. Sem oferta elegível: registrar resultado, não forçar downgrade/driver. Firmware/BIOS, instalação em lote, driver store delete, bypass de assinatura e segurança proibidos.
- CPU/energia: mapa de estacionamento via CPU Sets, contagem correta incluindo grupos/SMT e processo observado; perfil de energia clonado, CA, compatibilidade de índices, EPP e limites térmicos/OEM, preservar DC; restauração compare-and-swap. Overclock físico, undervolt e fan writes não integram release inicial. Nenhum teste modifica limites físicos.
- Debloat/uninstall: testar seleção, exclusões, dependências, escopo usuário/máquina, official removal, WebView2 protegido, Edge somente se oficialmente removível; fallback modificar/protegido. Registrar operações antes/depois; não desligar Defender/Update/auditoria/anti-cheat.
- Para cada combinação: equipamento/ID anonimizados, OS, driver instalado/fornecedor/versão, cenário, método, resultados, evidência, rollback/limitação. Modelo de matriz: `hardware_id,os_build,rid,capability,driver_version,operation,pre_state,post_state,rollback_result,status,evidence`. Não publicar suporte ativo para combinações sem homologação. Bloquear AC74 se matriz de escopo anunciado incompleta.

## 5. AC75 — Benchmarks reais: jogos e TikTok LIVE Studio

Usar PresentMon/ETW oficial em modo de coleta externa, sem injeção ou contorno de anti-cheat, respeitando as regras do jogo. Testes somente em máquina física autorizada, jogo/cena estável e ambiente reproduzível; carga de live local ou privada autorizada. Manter qualidade de captura/encoder, resolução, preset, bitrate, FPS, limite de FPS, temperatura inicial, versão de drivers e build iguais.

- A: jogo sozinho sem IGNITE.
- B: jogo + live sem IGNITE.
- C: jogo + live com IGNITE em monitoramento (overhead C–B).
- D: jogo + live com uma ação homologada do IGNITE (efeito D–C).

Executar Valorant em treino permitido e outro jogo GPU-bound; pelo menos 5 repetições/pares comparáveis por condição por máquina, conforme docs/07 e docs/15, ordem balanceada/alternada. Registrar aquecimento, duração, dados brutos, exclusões justificadas, variabilidade, temperatura, potência, CPU/GPU/RAM, impacto no encoder e qualidade da transmissão. Reportar FPS médio, 1% low, P99 do frametime, stutter, margem de variação e delta pareado. Não prometer ganhos, média por hardware só com amostras identificadas/coortes e método; não inventar resultados nem FPS estimado como se medido. Se nenhum ambiente de live/jogos autorizado, BLOCKED e pedir condições requeridas.

## 6. AC76 — Auditoria independente, correções e reteste

Revisor distinto do implementador sempre que tecnicamente disponível; em Antigravity use outra família de modelo se possível, com handoff. Auditar fonte real e diffs no commit candidato, documentação, dependências, licenças, arquitetura, estados, validação de entradas, permissões/UAC, IPC/ACL/identidade, journal, recuperação, atomicidade, segurança de paths, atualizações, assinatura, privacidade, UI/acessibilidade, consumo e regressões. Rodar analyzers, testes negativos, ferramentas de vulnerabilidades e SBOM de dependências diretas e transitivas; registrar versions, fonte, resultados e triagem. Não desativar scanner para passar. 
- Cada achado: ID, severidade, arquivo/linha, reprodução, impacto, correção/commit e evidência do reteste. Falha impeditiva ou risco alto/crítico não resolvido bloqueia release.
- Corrigir iterativamente e repetir testes afetados + regressão. Auditor deve revisar estado final, não só primeira revisão.
- Registrar auditoria sem independência se foi apenas autorrevisão. Não declarar auditoria independente concluída por engano.

## 7. Empacotamento, assinatura e entrega

Gerar candidato em Windows; revisar manifestos, files e installer Inno Setup. Testar instalação/upgrade/uninstall em VM limpa, outputs e rollback. Distribuição pública só após gates AC01–AC76 obrigatórios, incluindo homologação de escopo anunciado. Assinatura Authenticode dos binários/instalador com certificado legítimo ou serviço de assinatura aprovado, chaves protegidas, timestamp apropriado e verificação `signtool verify /pa /v <arquivo>`. Não usar certificado autoassinado como substituto de confiança pública nem desativar SmartScreen/reputação; não prometer ausência de alertas. Certificação oficial Microsoft não é feita pelo agente; se for exigida por canal/contrato, encaminhar processo e aguardar aprovação real. Se certificado/assinatura indisponível, somente build de teste marcada não assinada, não release público.

Arquivos finais, se aprovados: IGNITE.exe + todos os componentes necessários na pasta publish; IGNITE_Setup_x64.exe; source/solution, lockfiles, README, assets, documentação e novo ZIP completo preservando instruções, imagens, catálogo e testes atuais. Se mudar layout, atualizar imagens e manifesto. Sem EXE falso ou placeholder.

## 8. Fechamento e critérios de entrega

Crie `reports/FINAL_AUDIT.md`, `reports/RELEASE_DECISION.md`, scorecard técnico por módulo, matriz de hardware e relatório de benchmark; evidências por commit. Atualize `catalog/acceptance.csv` e `catalog/release_closure.csv` (AC72–76) conforme execução real.

| Status | Uso |
|---|---|
| PASS | Critério cumprido, evidência verificável no commit/ambiente indicado |
| FAIL | Teste executado, critério não cumprido |
| BLOCKED | Pré-requisito ou autorização indisponível, causa e próximo passo |
| NOT_RUN | Não executado |
| N/A | Somente justificativa de escopo documentada e revisada |

**Regras de conclusão:** não finalizar com mera descrição; realizar todo trabalho liberado e evidenciar. Se faltar equipamento, fonte, VM, SDK, assinatura ou autorização, indicar exatamente o que pedir ao usuário; não manter promessas como "garantido". Publicação bloqueada se gate obrigatório não aprovado. Registrar quais funções são somente leitura/condicionadas. Repetir testes após correção, validar arquivos/ZIP e SHA-256. Não marcar homologação oficial, benchmark ou teste físico a partir de fixtures, simulação ou revisão estática. Código fonte final e evidências são obrigatórios; qualquer nota deve distinguir maturidade documental e funcionamento real.

## Fontes oficiais de implementação (referências verificáveis)

- WPF e MSBuild: https://learn.microsoft.com/en-us/dotnet/core/project-sdk/msbuild-props-desktop
- .NET SDK: https://learn.microsoft.com/en-us/dotnet/core/tools/
- SignTool e assinatura: https://learn.microsoft.com/en-us/windows/win32/seccrypto/using-signtool-to-sign-a-file
- Verificação de assinatura de driver: https://learn.microsoft.com/en-us/windows-hardware/drivers/install/verifying-the-release-signature
- Demais APIs, segurança e referências primárias: catalog/sources.json e docs/12_SOURCES.md do kit 3.1.

**Ordem final ao Antigravity:** Comece agora pela auditoria de ambiente e repositório, confirme a linguagem e migre para C# se necessário. Execute AC72–76 na ordem e com evidências, respeitando os limites de autorização e sem abandonar as tarefas independentes. Não entregue somente um plano.
