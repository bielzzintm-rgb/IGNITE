# TOKEN_BUDGET.md — Política de Orçamento de Contexto e Roteamento

> Nota de honestidade: os percentuais abaixo representam uma política interna de planejamento de contexto do projeto, **não** uma medição em tempo real da telemetria de cotas do provedor (que não é exposta via API ao agente).

## 1. Alocação de Planejamento
| Faixa | Alocação | Escopo |
|---|---|---|
| Implementação e integração | Até 60% | Solução .NET 10, módulos Core/Hardware/Monitor/Windows/Benchmark/Broker/WPF, instalador |
| Pesquisa e resolução de problemas | ~20% | Auditoria inicial, provisionamento de SDK/ferramentas, diagnóstico de erros de build/API |
| Revisão, testes e auditoria | Mínimo 20% | xUnit, testes adversariais, auditoria por especialidade, empacotamento, validação ZIP |

## 2. Capacidades e Modelos Observados no Ambiente
- **Modelo ativo nesta sessão**: Gemini 4 Neon (High) — utilizado para arquitetura, segurança, implementação C#/WPF, revisão e auditoria.
- **Subagentes disponíveis via `invoke_subagent`**:
  - `self` (herda modelo atual)
  - `research` (somente leitura, sandbox)
  - `browser` (modelo `flash` por padrão)
  - `image-generator` (geração/edição de assets como ícone `.ico` / referências)
- **Modelos de subagente suportados**: `inherit`, `pro`, `flash`, `flash_lite`.
- **Roteamento automático Claude Opus/Sonnet**: não há troca automática programática para família externa fora dos perfis `inherit`/`pro`/`flash`/`flash_lite` desta sessão; portanto, `HANDOFF.md` registra explicitamente a recomendação de modelo para retomada manual caso o usuário alterne o modelo na interface do Antigravity.

## 3. Controles de Eficiência Ativos
1. `CONTEXT_INDEX.md` consolidado na Etapa 1 para eliminar releituras integrais dos 20 documentos em `docs/`.
2. Saídas extensas de `dotnet build`, `dotnet test` e `dotnet publish` gravadas em `reports/logs/`.
3. Checkpoints estruturados após cada fase em `PROJECT_STATE.md`, `IMPLEMENTATION_STATUS.md` e `docs/11_STATUS.md`.
4. Nenhum requisito de segurança, teste ou auditoria reduzido para economia de contexto.
