# PROJECT_STATE.md — IGNITE 3.1

**Atualizado em:** 2026-12-18  
**Versão:** `3.1.0-dev` (Canal de Desenvolvimento — Não Assinado)  
**Branch de backup NEXCORE 2.2:** `backup/nexcore-2.2-pre-ignite` (tag `v2.2.0-nexcore-baseline`, commit `7536d12`)

## Estado Atual
- **Migração IGNITE 3.1:** **CONCLUÍDA** em código C#/.NET 10 LTS WPF/MVVM, compilada em Release (`-warnaserror`, 0 avisos, 0 erros), testada (`20/20` xUnit + `47/47` portões Python + `Invoke-ReleaseEvidence.ps1`), auditada por subagente independente (6/6 High corrigidas), publicada self-contained (`win-x64`) e empacotada com instalador Inno Setup 6.7.3 + ZIP portátil + ZIP de entrega consolidada validado em pasta limpa.
- **Critérios de Aceitação (`AC01`–`AC76`):** `56 PASS` | `20 BLOCKED` (apenas recursos externos: certificado público, VM limpa, hardware multi-vendor, benchmarks em jogos) | `0 FAIL`.
- **Segurança:** `0` vulnerabilidades NuGet transitivas, `0` drivers de kernel (`FORBIDDEN_DRIVERS=0`), zero mutação no host de desenvolvimento.

## Artefatos Principais
- Executável publicado: `artifacts/publish/win-x64/IGNITE.exe` + `artifacts/publish/win-x64/Ignite.AdminBroker.exe`
- Instalador Windows x64: `artifacts/installer/IGNITE_Setup_x64.exe`
- Pacote Portátil: `artifacts/IGNITE_v3.1.0-dev_Portable_win-x64.zip`
- Entrega Consolidada Autocontida: `artifacts/IGNITE_v3.1.0-dev_ENTREGA_COMPLETA.zip`
- Evidências de Release (`AC72`): `reports/release_evidence_run/`
- Auditoria Final & Scorecard: `reports/FINAL_AUDIT.md`, `reports/SCORECARD.md`, `reports/ACCEPTANCE_MATRIX_76.md`
- Capturas Reais dos 4 Temas e Fluxos: `reports/screenshots/ignite31_01..13.png`
- SBOM & Hashes SHA-256: `reports/SBOM.cdx.json`, `reports/SHA256SUMS_ARTIFACTS.txt`
