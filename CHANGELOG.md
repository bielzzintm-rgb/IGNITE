# CHANGELOG — IGNITE (anteriormente NEXCORE)

## [6.0.4-dev] — 2026-12-20 (Endurecimento do Instalador para Windows 11, Manifestos e Microsoft Artifact Signing)

### Correções e Melhorias de Compatibilidade Windows 11
- **Remoção do acesso a `HKCU\...\Run` durante a instalação (`installer/IGNITE.iss`):** removida a seção `[Registry]` que abria `Software\Microsoft\Windows\CurrentVersion\Run` durante o setup (gatilho comum de falsos positivos heurísticos em antivírus); a limpeza da entrada opcional de inicialização agora ocorre estritamente na desinstalação via `RegDeleteValue`.
- **Manifestos Windows 10/11 atualizados em ambos os executáveis:**
  - `src/Nexcore.Desktop/app.manifest`: atualizado `assemblyIdentity` de `3.1.0.0` para `6.0.4.0` e adicionado `longPathAware=true`.
  - `src/Nexcore.AdminBroker/app.manifest` (novo): identidade explícita `IGNITE.AdminBroker` (`6.0.4.0`), `level="asInvoker"`, `longPathAware=true` e GUID oficial de compatibilidade Windows 10/11 (`{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}`).
- **Pipeline pronto para Windows 11 Smart App Control (`scripts/sign.ps1` + `installer/IGNITE.iss` + `docs/WINDOWS11_SIGNING_GUIDE.md`):**
  - Suporte nativo ao **Microsoft Artifact Signing (antigo Azure Trusted Signing)** via `Azure.CodeSigning.Dlib.dll` + `timestamp.acs.microsoft.com`, além de certificados OV/EV locais.
  - Suporte integrado ao `SignTool` + `SignedUninstaller=yes` no Inno Setup (`-Stage BuildSignedInstaller`), assinando `IGNITE.exe`, `Ignite.AdminBroker.exe`, `unins000.exe` e `IGNITE_Setup_x64.exe` em um único comando assim que o certificado público for conectado.

## [6.0.3-dev] — 2026-12-20 (Debloat Real: Copilot, Apps Inúteis e Privacidade/Telemetria HKCU Reversível)

### Melhorias e Correções (baseadas em Chris Titus WinUtil, Raphire Win11Debloat e Microsoft Learn)
- **Privacidade, anúncios e telemetria opcional (`HKCU`, 100% reversível com CAS):**
  - Implementados 10 ajustes seguros no escopo do usuário em `PrivacyAndRegistryService` com snapshot prévio em SQLite, confirmação por leitura independente (readback) e botão **Restaurar privacidade** (Compare-and-Swap que respeita mudanças manuais do usuário):
    1. ID de publicidade (`AdvertisingInfo\Enabled = 0`)
    2. Experiências personalizadas com dados de diagnóstico (`TailoredExperiencesWithDiagnosticDataEnabled = 0`)
    3. Pedidos de avaliação da Microsoft (`Siuf\Rules\NumberOfSIUFInPeriod = 0`)
    4. Instalação silenciosa de apps patrocinados (`SilentInstalledAppsEnabled = 0`)
    5. Sugestões e anúncios no Menu Iniciar (`SubscribedContent-338388Enabled = 0`)
    6. Conteúdo sugerido nas Configurações (`SubscribedContent-338393Enabled = 0`)
    7. Dicas e anúncios flutuantes (`SoftLandingEnabled = 0`)
    8. Anúncios e curiosidades na tela de bloqueio (`RotatingLockScreenOverlayEnabled = 0`)
    9. Busca web do Bing na pesquisa local (`BingSearchEnabled = 0`)
    10. Ocultar botão do Microsoft Copilot na barra de tarefas (`ShowCopilotButton = 0`)
- **Remoção real de apps pré-instalados inúteis direto no Debloat (com confirmação):**
  - Cobertura expandida em `AppInventoryService` e `DebloatChecklistService`: **Microsoft Copilot**, Clipchamp, Bing News/Weather/Search/Finance/Sports, Solitaire, Cortana legado, Dicas (`Getstarted`), Hub de Feedback, Office Hub, Mapas, Mixed Reality, 3D Viewer e Skype — removidos pelo método oficial `Remove-AppxPackage` no usuário atual (reinstaláveis pela Microsoft Store), protegendo explicitamente `PeopleExperienceHost`, `WebView2`, `Microsoft Store`, `Segurança do Windows`, `Edge Update` e runtimes.
- **Serviços opcionais em modo Manual (filosofia WinUtil):**
  - Expandida a lista central auditada (`catalog/service_selection_policy.json`) de 14 para **18 serviços opcionais seguros** (`+TrkWks`, `lfsvc`, `WerSvc`, `stisvc` em `Manual`), preservando Defender, Windows Update, Firewall, Rede, Áudio, Bluetooth, Biometria, Store, Xbox, Anti-cheat e `DiagTrack` protegidos.
- **Pré-debloat Recomendado em 1 clique atualizado:** pré-seleciona serviços opcionais, os 10 ajustes de privacidade/anúncios/Bing/Copilot, apps inúteis instalados, inicialização extra do usuário e temporários antigos — sem aplicar nada antes da sua confirmação.

## [6.0.2-dev] — 2026-12-20 (Debloat 1-Clique, FPS Instantâneo, Energia/Suspensão, Servidor de Drivers e Linguagem Simples)

### Melhorias e Correções
- **Medidor de FPS instantâneo (correção do atraso ao cair para 40 FPS):**
  - Adicionada janela deslizante rápida de 800 ms em `PresentMonLiveCaptureService` para o FPS em tempo real (antes fazia média de 2.000 quadros, levando até 50 s para refletir 40 FPS) + redução do intervalo de atualização para 180 ms e buffer ETW de 16 KB. Estatísticas de Mínimo fluido (1% Low) e Picos de atraso (P99) preservam a janela estatística completa.
- **Debloat funcional + Pré-debloat Recomendado em 1 clique + integração em Desempenho:**
  - Habilitados 14 serviços opcionais auditados, seguros e reversíveis na política central (`catalog/service_selection_policy.json` + `OptionalServicesDebloatService`), mantendo Defender, Windows Update, Firewall, Rede, Áudio, Bluetooth, Biometria, Store, Xbox e Anti-cheat permanentemente protegidos.
  - Adicionado botão **Pré-debloat Recomendado** (marca automaticamente serviços opcionais sem uso, inicialização extra do usuário e arquivos temporários antigos, sempre exigindo confirmação antes de aplicar) e limpeza efetiva de temporários confirmados no checklist.
  - **Debloat e limpeza** integrado organizadamente como sub-aba dentro de **Desempenho** (preservando navegação e todos os testes).
- **Conferência de Energia, Suspensão e velocidade de resposta:**
  - Corrigido o GUID real do Windows para `PERFEPP` (`36687f9e-e3a5-4dbf-b1dc-15eb381c6863`, verificado via `powercfg /qh`) em `PowerPlanService` e `NativeCpuBoostService`.
  - Adicionada leitura real dos tempos de **Suspensão automática** e **Hibernação automática** (`SUB_SLEEP` / `STANDBYIDLE` / `HIBERNATEIDLE`).
  - Reduzido o aquecimento inicial da telemetria de 1.000 ms para 250 ms e intervalo ativo para 850 ms.
- **Servidor independente de drivers ativo no GitHub Releases:**
  - Configurado `config/driver_catalog.json` apontando para `https://github.com/bielzzintm-rgb/IGNITE/releases/latest/download/driver_manifest.json` com chave pública ECDSA P-256 dedicada (separada da atualização do app), redirecionamento HTTPS validado contra allowlist e 0 chamadas automáticas ao Windows Update.
- **Linguagem amigável em português claro:**
  - Substituídos códigos internos e jargões intimidadores (`P99 MS`, `1% LOW`, `CLICK-THROUGH`, `OP01/02/03`, `CAS`, `readback`, `HKCU\Run`, `WPR/ETW`, `AboveNormal/BelowNormal/EcoQoS`, `DISM /CheckHealth`) por explicações simples em todo o HUD, telas principais e janelas de confirmação.
- **Validação:** `160/160` testes xUnit PASS, `100/100` ciclos `--stress-optimize-100` PASS (`p95 = 1,54 ms`), `FORBIDDEN_DRIVERS=0`, `Ignite.AdminBroker v6.0.2`.

## [6.0.1-dev] — 2026-12-19 (Qualidade, Estabilidade, Segurança e Auditoria Integral)

### Correções Críticas e Estruturais (`B01`–`B08` + 13 Achados da Auditoria Independente)
- **B01 / B02 (P0/P1 — Estabilidade WPF "Otimizar agora"):**
  - Causa raiz comprovada via Windows Event Viewer (`Id 1000/1026`, 3 crashes na v6.0.0 em `MainViewModel.cs:852` por mutação cross-thread de `LoaderCompletedItems`).
  - Substituído `Progress<T>` por `StaSafeFlowProgress` thread-safe com coalescing latest-wins, correlação `runId`, guarda atômica `Interlocked` `_optimizeBusyGate`, gerenciamento atômico de `_optimizerCts`, `InvokeUiSafeAsync` seguro no shutdown, mapeamento exaustivo de `TerminalState` (`Done/Partial/Blocked/Cancelled`) e log estruturado sanitizado (`SafetyPolicy.RedactSensitiveText` + `correlation_id` + stack trace redigido + rotação 2 MiB).
  - Novo modo de validação `--stress-optimize-100`: **100/100 ciclos PASS no host** (`p95 = 1,25 ms`, `0` crashes) e **100/100 ciclos PASS na Windows Sandbox limpa sem SDK** (`p95 = 1,77 ms`, `0` crashes).
- **B03 (P1 — Efetividade do Ciclo "Otimizar agora"):**
  - `GuidedOptimizationOrchestrator` executa ações reais mensuráveis: `DnsFlushResolverCache()` nativo e limpeza congelada em OP01 de `%TEMP% >24h` (anti-reparse, anti-TOCTOU, `PlanHash` recomputado e verificado em OP02, `<24h` e pastas pessoais preservados).
- **B04 (P0 — Motor E2E do Catálogo Independente de Drivers):**
  - Substituído stub por `RunDefaultIndependentScanAsync` + `MatchCatalogOffers` + `DownloadAndVerifyDriverOfferAsync` (HTTPS/host allowlist, `AllowAutoRedirect=false`, `UriBuilder` para `.sig`, ECDSA/RSA-PSS, sequência monotônica persistida em SQLite WAL, matching exato de HWID/OS/Arch/Versão, bloqueio de downgrade/classes críticas, SHA-256 + `WinVerifyTrust` com `WTD_REVOCATION_CHECK_CHAIN`, 0 chamadas ao WUA).
  - `config/driver_catalog.json` mantido honestamente como `configured: false` até provisão de URL e chave de produção.
- **B05 / B06 (P0/P1 — CPU Boost Nativo e Telemetria Térmica Desacoplada):**
  - `NativeCpuBoostService` lê, pré-visualiza, aplica, faz readback e restaura via CAS `PERFBOOSTMODE` e `PROCFREQMAX` dentro dos limites OEM (preservando bateria/DC e Core Parking; `RolledBack` impede mutação de plano OEM original).
  - `ThermalTelemetryReading` desacoplado de `WheaHealthy` e `SupportsThrottleMinMax`; `MaximumAc` bloqueado fail-closed sem sensor térmico real fresco (`<=15s`) e seguro (`<90 °C`) em todas as rotas (`F20`, `CP02`, `PowerPlanService`, `AdminBroker`).
- **B07 (P1 — Separação Clock Base vs Medido):**
  - `HardwareMetricsProvider` separa `BaseFrequencyMhz` (`Estimated`) de `FrequencyMhz` (`Valid` somente via contador dinâmico; nunca rotula registro estático como observado ao vivo).
- **B08 (P1 — Política Central Única de Serviços):**
  - `ServiceSelectionPolicyCatalog` centraliza `catalog/service_selection_policy.json` (`default_services_write_allowlist: []`, deny-by-default) de forma idêntica no Desktop UI e `Ignite.AdminBroker`.
- **Instalador (`installer/IGNITE.iss`):**
  - Versão `6.0.1` (`6.0.1.0`), `restartreplace` para tolerância a scans transitórios de AV durante upgrade in-place; **6/6 gates PASS** na Windows Sandbox limpa (instalação, broker, `--compat-audit` offline, stress 100x, upgrade preservando `recovery/ignite_journal.db`, desinstalação limpa preservando dados do usuário).

### Testes, Auditoria e Curadoria
- **157/157 testes xUnit PASS** (`76` Unit + `59` Security + `22` Integration), `0` erros, `0` avisos (`-warnaserror`), `0` CVEs NuGet.
- **193/193 arquivos próprios (100%)** revisados em `reports/CODE_COVERAGE_REVIEW.csv` com `0` achados P0/P1/P2 abertos na auditoria independente (`reports/AUDIT_FINDINGS_6.0.1.md`).
- Curadoria completa de dependências e candidatas em `reports/LIBRARY_REVIEW.csv` (`LibreHardwareMonitorLib` formalmente rejeitada por violar política driver-free/HVCI).
- Classificação final de liberação mantida honestamente como **`dev` (não assinada / não aprovada para distribuição pública)** até provisão das pendências externas (`B09` feed HTTPS updater, `B10` certificado Authenticode comercial, `B11` multi-hardware físico e benchmarks A/B/C/D, feed oficial de drivers).

## [6.0.0-dev] — 2026-12-19
- Revisão Fontes 6.0: inventário completo de serviços SCM, 30 dicas de serviços, linguagem simples PT-BR, comparador de planos Quick CPU, hibernação R2 e SvcHost somente leitura, motor de compatibilidade `PlatformCompatibilityEngine` (9 tiers × 14 gates), validação em Windows Sandbox limpa.

## [5.5.0-dev] — 2026-12-18
- Núcleo funcional 5.5, loader global inferior esquerdo, `OperationOrchestrator`, Rede/DNS nativo, Biblioteca de Jogos, Saúde do PC (ClamAV/Quarentena/SFC/DISM/SMART), `Ignite.ReleasePublisher`.
