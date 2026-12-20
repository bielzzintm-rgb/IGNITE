# 23 — Agentes declarados, curadoria e seleção de dependências
Estes são papéis de execução do Antigravity; não promessa de instalação, disponibilidade de modelos, paralelismo ou agentes automáticos. Verifique ferramentas, plugins, skills e permissões reais primeiro. Se não houver suporte nativo, rode as etapas sequencialmente no Gemini disponível, com checkpoints separados e uma segunda rodada de auditoria. Nunca invente agente executado.

| Papel | Entrega obrigatória | Limite |
|---|---|---|
| Coordenador / arquitetura (Gemini) | PLAN.md, mapa repo/versão, matriz 245 AC + adicionais, fila de fontes, tarefas e checkpoints | Se repo ausente, bloquear implementação, pedir insumo |
| Analista de anexos | inventário/hash/PE/contêiner, leitura estática, operações por linha, pendências de senha/formato | apenas leitura de conteúdo autorizado, sem execução ou envio externo |
| Curador de vídeos | metadados, timestamps reais, paráfrases, comparação oficial, registro de lacunas | sem vídeo inventado; sem copiar transcript integral; sem executar comandos |
| Especialista Windows/desempenho | mapear operações SCM/AppX, energia, registro, armazenamento, métricas, compatibilidade e integração original C# | sem novas permissões, sem redução indiscriminada de serviços |
| Curador de drivers/atualização | match PnP e origem/pacotes de fabricantes, feed assinado, licença e rastreio sem WUA | não copiar banco privado ou usar catálogo não auditado |
| Curador de dependências/segurança | LIBRARY_REVIEW.csv, árvore transitiva, licenças, versões, SBOM, análise de supply-chain | não instalar antes de aprovação técnica e permissões |
| Executor | diffs pequenos, código real, testes e readback por etapa, UI, contratos e integração | não executar scripts de referência, preservar arquitetura e contratos |
| Auditor independente | relatório achados por requisito, arquivo/linha, teste, correção/reteste; regressão, build, instalador, Windows, hardware | não conceder PASS sem prova; quando mesmo modelo, rodada separada, revisar diff a partir do checkpoint |

## Roteamento e economia de tokens
Leia primeiro AGENTS, master, docs 22–24, filas/templates, depois somente docs e código relevantes à fase. Use índice e relatório de evidência compartilhados em vez de repetir arquivos brutos/transcrições em cada conversa. Cada tarefa de agente inclui IDs, arquivos, limites, saída estruturada, status e próximos passos. Gemini conduz execução. Claude é opcional para revisão independente se disponível e autorizado; não exigir troca automática de modelo. Em cada fase commit/checkpoint, HANDOFF.md (resumo, testes, pendências, hashes, próximos IDs), só trechos necessários. Agentes não alteram o mesmo arquivo em paralelo; coordenador resolve conflitos. Pare em permissão sensível e solicite autorização mínima.

## Bibliotecas: avaliação obrigatória antes de incorporar
Preferir APIs Windows nativas e C# do projeto real a dependências desnecessárias. Dependências atuais não estão automaticamente aprovadas. Criar registro por biblioteca/SDK/plugin/skill externo, inclusive ferramentas de laboratório, NuGet transitivos, binários e drivers. Registrar fornecedor, URL oficial, repo/commit, versão fixada, origem do artefato, hash/assinatura quando aplicável, licença/NOTICE/copyleft e redistribuição, manutenção, vulnerabilidades, dependências, suporte Windows e arquitetura, integração, testes e alternativa nativa. Nunca incluir bibliotecas somente por popularidade ou descrição de README. Não usar repositórios forks desconhecidos, download via script de instalação remoto, versões flutuantes ou permissões amplas. Se plugin/skill não disponível ou licenciado, use checklist manual.
- Pontuar 0–5 separadamente: procedência, licença, manutenção, compatibilidade, segurança, efetividade API, testabilidade, custo/overhead. N/D = não avaliado. Justificar via fonte e teste; média é ferramenta de priorização, não autorização. Bloqueio eliminatório: origem/redistribuição incerta, vulnerabilidade crítica não corrigida, driver/assinatura não confiável, incompatibilidade, ausência de API suportada ou ausência de recuperação necessária. Alterações R2 exigem autorização/gate específico.
- Exemplos de candidatos, NÃO aprovados por esta lista:
  - Laboratório: Python zipfile, analisador PE sem execução, 7-Zip oficial; não empacotar esses utilitários no IGNITE.
  - Debloat: Sycnex/Windows10Debloater, Raphire/Win11Debloat, ChrisTitusTech/winutil como referências de conceitos, não executar nem importar listas; implementar via SCM, AppX APIs e políticas documentadas; comparar licença e estado de manutenção.
  - CPU: PowrProf e APIs de energia documentadas; Quick CPU só referência de comportamento e leitura de plano existente. Sem OC físico em CPU.
  - Drivers: SetupAPI/CM, WinVerifyTrust/CAT, PnPUtil/DiInstallDriver, catálogos oficiais OEM via publisher autorizado e importação local; SDIO/Driver Booster apenas referência conceitual (não copiar base privada nem consumir mirrors sem licença e procedência); WUA somente via opção avançada explícita.
  - Métricas: PDH, ETW/PresentMon, contadores/sensores suportados; manter política de amostra 5.5, medir custo.
  - Saúde/segurança: engine ClamAV/FreshClam auditada, Defender opcional, limites/licenças e cofre já definidos.
  - UI: WPF e ícones Lucide locais, pinados, acessibilidade, quatro temas.
- Consulte fonte oficial, release upstream e advisories; valide pacote efetivo e transitivos com NuGet Audit (SDK compatível, incluir transitivos; documentar comando real e feeds), lockfile, SBOM, NOTICE e análise de binários/telemetria. Instalação só após revisão, com autorização para download; reavaliar a cada atualização. Dependência que não puder ser validada fica BLOCKED; não trocar por biblioteca desconhecida.
