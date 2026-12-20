# IGNITE 3.1 — Scorecard Final com Evidências (0–10)

**Data:** 2026-12-18 | **Versão:** `IGNITE 3.1.0-dev`

> **Separação obrigatória de maturidade (Seção 20 do Protocolo & `docs/19_SCORECARD.md`):**
> - **Maturidade da Especificação (Kit IGNITE 3.1):** **9,2 / 10** (33 docs, 15 catálogos, 76 ACs, 38 assets, 5 validadores e 2 projetos C# de referência 100% PASS).
> - **Maturidade da Implementação (Código-fonte, Binário e Testes Locais):** **8,7 / 10** (C#/.NET 10 LTS WPF/MVVM completo, 0 warnings/0 erros, 0 CVEs, 20/20 xUnit, 56/76 ACs PASS, auditoria independente com 6/6 High corrigidas, UI real validada nos 4 temas).
> - **Prontidão para Distribuição Pública:** **4,5 / 10 — BLOQUEADA (`3.1.0-dev`)** (aguarda certificado Authenticode público `AC36`, VM limpa `AC37/AC73`, hardware multi-vendor `AC74` e benchmarks de jogos `AC75`).

| Dimensão | Nota (0–10) | Evidência Verificável e Justificativa Honesta |
|---|---:|---|
| **Arquitetura** | **9,0** | 8 projetos bem isolados (`Core`, `Recovery`, `Hardware`, `Monitor`, `Windows`, `Benchmark`, `AdminBroker`, `Desktop`), UI `asInvoker` separada de `Ignite.AdminBroker`, 0 drivers de kernel, locks corrigidos após auditoria. |
| **Qualidade do código** | **9,0** | `dotnet build -c Release -warnaserror` com 0 avisos/0 erros em `.NET 10.0.405`; 6/6 High + 9 Medium/Low da auditoria independente corrigidas e retestadas. |
| **Interface** | **9,2** | Fidelidade comprovada nas 13 capturas reais (`reports/screenshots/ignite31_01..13`), 9 áreas + rodapé, 4 temas exatos (`design_tokens.json`), `ignite.ico` multi-resolução, zero emerald legado. |
| **Usabilidade** | **8,8** | `Início` limpo com 8 ações rápidas independentes, busca global `Ctrl+K`, checklist granular de Debloat ordenando elegíveis primeiro, `OP01`→`OP02`→`OP03` transparente. |
| **Animações** | **8,5** | Transições discretas de `150 ms` (dentro de 120–180 ms), respeito automático a `ClientAreaAnimation`, silenciadas em Alto Contraste e Workload; estrelas estáticas esparsas somente no cabeçalho roxo. |
| **Funcionalidades** | **8,8** | Todos os 20 módulos (`F01`–`F20`) + vistas auxiliares (`CP01`, `CP02`, `DB01`, `DR02`–`DR05`, `WB01`) reais e conectados a APIs nativas Win32; ações mutantes permanecem em modo prévia até homologação em VM. |
| **Desempenho** | **8,0** | CPU em primeiro plano caiu **58,8%** (`1,60%` → **`0,66%`** em 15s idle bench real); RAM self-contained WPF em `218,3 MB` WS (`159,8 MB` privado — `KI-006`). |
| **Segurança** | **9,3** | 0 CVEs transitivos, NamedPipe ACL + 9 testes adversariais no broker, anti-reparse/anti-TOCTOU no Storage e Migration, `WebView2`/Edge protegidos, fail-closed em AC/CPMAXCORES/WUA/Capacidades, `0` drivers inseguros. |
| **Compatibilidade** | **7,5** | Validado ao vivo em Windows 11 Pro Build `26300` x64 (AMD Ryzen + Radeon); matriz multi-vendor Intel/NVIDIA/notebooks/VM limpa pendente (`AC73`/`AC74`). |
| **Recuperação** | **9,0** | SQLite WAL + `synchronous=FULL` + SHA-256, motor Compare-and-Swap testado contra mudança externa e R2, migração atômica copiando tríade WAL `.db/-wal/-shm` preservando legado. |
| **Bibliotecas** | **9,5** | Apenas pacotes oficiais Microsoft/CommunityToolkit/SQLitePCLRaw (`2.1.14`), lockfiles determinísticos `--locked-mode`, SBOM CycloneDX 1.5, 0 vulnerabilidades. |
| **Testes** | **8,6** | `20/20` xUnit (`12` Unit + `5` Integration + `3` Security em 3 TRX via `Invoke-ReleaseEvidence.ps1`) + `47/47` asserções nos 5 validadores Python + `FrameMath` + `Contracts31` + render/smoke/idle ao vivo; testes destrutivos em VM pendentes. |
| **Instalador** | **8,5** | `IGNITE_Setup_x64.exe` compilado com Inno Setup 6.7.3 (`49,4 MB`), x64, `MinVersion=10.0.19044`, `ignite.ico`, `SetupLogging=yes`, sem exclusão elevada de `%LOCALAPPDATA%`; instalação em VM limpa pendente (`AC24`). |
| **Distribuição** | **4,5** | Artefatos íntegros com manifesto SHA-256 e ZIP validado em pasta limpa; **BLOQUEADO** para público sem assinatura Authenticode legítima (`AC36`) e homologação VM/hardware (`AC73`–`AC75`). |
| **Documentação** | **9,4** | 33 docs do kit sincronizados, `ACCEPTANCE_MATRIX_76.md`, `FINAL_AUDIT.md`, `PERFORMANCE_REPORT.md`, `USER_MANUAL.md`, `KNOWN_ISSUES.md`, `CHANGELOG.md` e `HANDOFF.md` atualizados. |
| **Manutenibilidade** | **9,2** | MVVM limpo, contratos puros em `Ignite31Contracts`, governança de contexto em `PROJECT_STATE.md`/`HANDOFF.md`, lockfiles reproduzíveis e histórico Git com tag de backup `v2.2.0-nexcore-baseline`. |
