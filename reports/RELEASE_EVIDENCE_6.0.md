# IGNITE 6.0 (Revisão Fontes) — Relatório de Evidências de Release

- **Build:** `IGNITE 6.0.0-dev` (`AssemblyVersion 6.0.0.0`, `FileVersion 6.0.0.0`, `Sequence 4`, `win-x64`)
- **Status de distribuição:** `DEV / RELEASE_BLOCKED` (versão de desenvolvimento não assinada; não homologada para distribuição pública)
- **Data UTC:** 2026-12-19

## 1. Evidências Comprovadas nesta Entrega
1. **Validador do kit 6.0 (`validation/run_60_fontes.py`):** `PASS` (`EXIT=0`) sobre o kit puro de 459 arquivos.
2. **Curadoria das 9 fontes externas (`SRC6-01..11`):**
   - `SOURCE_INVENTORY.csv`, `SOURCE_EVIDENCE.csv`, `SOURCE_DECISIONS.md` completos e auditados.
   - `7/7` vídeos do YouTube (`FONTE-YT-01..07`) acessados ao vivo via navegador autorizado (`https://www.youtube.com` verificado pelo host), com títulos, datas, capítulos e minutagens reais.
   - `Windows10DebloaterGUI.ps1` (1.487 linhas) analisado estaticamente sem execução.
   - `Pack Lite Xerife Tech.exe` (5.898.794 bytes) analisado estaticamente (PE32 x86 sem assinatura, 15/15 entradas criptografadas) → `BLOCKED_PASSWORD_REQUIRED` sem quebra nem execução.
   - Nenhum binário ou script externo foi copiado ao repositório ou ao pacote de entrega (`SRC6-02`, `SRC6-16`).
3. **Auditoria de bibliotecas (`LIBRARY_REVIEW.csv`):** 12 entradas avaliadas com rubrica 0–5, zero CVEs (`dotnet list package --vulnerable --include-transitive`), zero drivers de kernel (`FORBIDDEN_DRIVERS=0`).
4. **Compilação e testes:**
   - `dotnet build Nexcore.sln -c Release -warnaserror`: **PASS** (`0` avisos, `0` erros, 12 projetos).
   - `dotnet test Nexcore.sln -c Release --no-build`: **PASS (`148/148`)** (`69` Unit incl. `CompatibilityMatrixTests` + `59` Security + `20` Integration).
   - **Validação em VM Limpa Real (Windows Sandbox, sem SDK .NET, offline):** **PASS (`6/6`)** em `Windows 11 Enterprise 24H2 Build 26100` (`4 GB RAM`) — instalação silenciosa (`0` `.sys`), `Ignite.AdminBroker --self-check`, `IGNITE.exe --compat-audit` (`is_vm=true`, `0` WUA, degradação `N/D` sem sensores), upgrade in-place preservando SQLite WAL e desinstalação limpa ([COMPATIBILITY_REPORT_6.0.md](COMPATIBILITY_REPORT_6.0.md)).
5. **Auditoria independente 6.0 (`reports/AUDIT_FINDINGS_6.0.md`):** `14/14` achados (`4 P0`, `5 P1`, `5 P2`) corrigidos e verificados com testes de regressão.
6. **Artefatos produzidos e validados:**
   - `artifacts/publish/win-x64/IGNITE.exe` (`6.0.0.0`) + `Ignite.AdminBroker.exe` (`6.0.0.0`, `--self-check` = 36 ops tipadas)
   - `artifacts/installer/IGNITE_Setup_x64.exe` (Inno Setup 6.7.3, `6.0.0.0`, upgrade in-place preservando `%LOCALAPPDATA%\IGNITE`)
   - `artifacts/IGNITE_v6.0.0-dev_Portable_win-x64.zip`
   - `artifacts/IGNITE_v6.0.0-dev_ENTREGA_COMPLETA.zip` (validado em extração limpa)
   - `artifacts/SHA256SUMS_6.0.txt`
   - `reports/SBOM_6.0.cdx.json` (CycloneDX 1.5)
   - `TRACEABILITY_6.0.csv` (**285** critérios rastreados: `245 AC` + `17 SRC6` + `8 DR6` + `15` revisão 5.5)
   - `reports/screenshots/ignite60_01..23_*.png` (23 capturas reais incluindo `900×700` compacto)
   - `reports/idle_bench_60_run1.txt` & `run2.txt` (2 rodadas reais: `0,55%–0,60%` CPU em bandeja, `81–83 MB` WS)

## 2. Bloqueios Explícitos para Distribuição Pública (`RELEASE_BLOCKED`)
- Assinatura digital Authenticode comercial (`SignTool` + timestamp RFC 3161) ausente.
- Feeds HTTPS de produção não configurados (`config/update_channel.json` e `config/driver_catalog.json` em `configured: false`).
- Hardware físico externo (Intel/NVIDIA/Notebook bateria/Win10 LTSC/ARM64) e benchmarks reais em jogos (A/B/C/D + TikTok LIVE) não executados neste ambiente *(VM limpa Windows 11 sem SDK já validada com PASS no Windows Sandbox)*.
- Scripts internos criptografados do `Pack Lite Xerife Tech.exe` bloqueados aguardando senha/fontes autorizadas.
