# IGNITE 3.1 — Plano de Migração e Auditoria de Pré-Implementação (`AC59`)

- **Data (UTC)**: 2026-12-18
- **Repositório base preservado**: `d:\Antigravity Projetos\NEXCORE`
- **Backup Git criado**: branch `backup/nexcore-2.2-pre-ignite` + tag `v2.2.0-nexcore-baseline` (commit `7536d12`)
- **Stack existente verificada**: C# / `.NET 10 LTS` (`SDK 10.0.405`) / WPF / MVVM — **já estruturado em C#/.NET 10**, dispensando reescrita do zero.

## 1. Validação do Kit IGNITE 3.1 (Pré-Implementação)
- `validation/check_kit.py`: **PASS** (`37` telas individuais + `1` atlas, `53` caminhos, `48` ações, `76` AC, `98` fontes, `20` módulos, `8` prompts).
- `validation/test_frame_math.py`: **PASS** (`7/7`).
- `validation/test_policy_contracts.py`: **PASS** (`12/12`).
- `validation/test_contracts31.py`: **PASS** (`19/19`).
- `validation/test_negative_gates.py`: **PASS** (`9/9` rejeições confirmadas após adicionar `ignore_patterns('.git','bin','obj','artifacts')` para Windows).
- `reference/FrameMath`: **PASS** (`dotnet run -c Release`).
- `reference/Contracts31`: **PASS** (`dotnet run -c Release`, após correção de `CA1861` em `Program.cs`).
- **Observação sobre "documento 34"**: o kit IGNITE 3.1 anexado contém `docs/01` a `docs/33_RELEASE_CLOSURE.md` (13 documentos de revisão 21–33 confirmados por `check_kit.py` linha 10). Nenhum arquivo `34_*.md` consta no pacote; todas as exigências de fechamento técnico de `docs/33_RELEASE_CLOSURE.md` e `catalog/release_closure.csv` (`AC72`–`AC76`) foram aplicadas integralmente.

## 2. Mapeamento de Preservação e Evolução (NEXCORE 2.2 → IGNITE 3.1)
| Componente | Ação de Migração | Preservação |
|---|---|---|
| Solução `Nexcore.sln` e projetos `Nexcore.*` | Preservar projetos/namespaces internos (conforme `docs/21_BRAND_MIGRATION.md` item 2); atualizar metadados de produto para **IGNITE 3.1**, `AssemblyName` Desktop → `IGNITE`, Broker → `Ignite.AdminBroker` | 100% do código, lockfiles, testes e IDs de ação preservados |
| Dados locais (`%LOCALAPPDATA%\NEXCORE`) | `BrandMigrationService` detecta settings/journal/snapshots/perfis legados, valida integridade SHA-256 e copia atomicamente para `%LOCALAPPDATA%\IGNITE` (idempotente e reversível; diretório antigo preservado como backup) | Zero perda de histórico/journal/ACL |
| Navegação | Evoluir de 6 áreas para **9 áreas principais** (`Início`, `CPU`, `Desempenho`, `Gaming`, `Debloat`, `Aplicativos`, `Drivers`, `Sistema`, `Recuperação`) + `Configurações` no rodapé | Todos os 20 módulos `F01`–`F20` + vistas auxiliares |
| Temas e Marca | Remover verde legado; aplicar identidade **IGNITE** sem subtítulo, logo foguete/órbita roxo (`brand/01_brand_reference.png`), ícone multiresolução `ignite.ico` (`16–256 px`), 4 temas exatos de `catalog/design_tokens.json` + override `SystemParameters.HighContrast` | Contraste WCAG AA (`≥4,5:1` texto, `≥3:1` UI) |
| Módulos Novos 3.1 | `NativeCpuTopologyReader` (`GetLogicalProcessorInformationEx` + `GetSystemCpuSetInformation` Parked), `PowerProfiles` (`CP02` CA Máximo sem parking), `TuningCenter` (`F20` read-only), `DriverCenterService` (`SetupAPI`/`CfgMgr32` CM_PROB 28/1 + WUA explícito), `DebloatChecklist` (`F07`/`DB01`/`DB02`), `AppInventory` (`F12`/`AP01` + regra Edge/WebView2), `FlowContract` (`OP01`–`OP03` sem drivers/tuning/energia/parking) | Todos catálogos mantidos `deny-by-default` (`approved: false`) |
| Instalador e Executáveis | `artifacts/publish/win-x64/IGNITE.exe`, `Ignite.AdminBroker.exe`, `artifacts/installer/IGNITE_Setup_x64.exe` | Zero drivers de kernel; build rotulado `dev-unsigned` até certificado comercial (`AC36`) |
