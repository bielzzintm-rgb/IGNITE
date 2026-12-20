# IGNITE 5.1 — EVIDÊNCIAS DE RELEASE E DECISÃO DE LIBERAÇÃO

**Data**: 2026-12-18  
**Versão**: `IGNITE 5.1.0-dev`  
**Classificação Oficial de Liberação**: **`DEV / RELEASE_BLOCKED`**  
*(Software real, compilado em Release, auditado 19/19 e funcional localmente; distribuição pública bloqueada exclusivamente por dependências externas de assinatura comercial, empacotamento legal/assinado do ClamAV e homologação em VM/laboratório físico.)*

---

## 1. Matriz de Critérios de Aceitação (152 ACs — `TRACEABILITY_5.1.csv`)

| Categoria | PASS | BLOCKED | FAIL | Total |
|---|---:|---:|---:|---:|
| Regressão IGNITE 4.0 (`AC01–AC110`) | 89 | 21 | 0 | 110 |
| Evolução IGNITE 5.1 (`AC111–AC152`) | 38 | 4 | 0 | 42 |
| **Total Consolidado** | **127 (83,6%)** | **25 (16,4%)** | **0 (0,0%)** | **152** |

> `catalog/acceptance.csv`, `catalog/*.json`, `assets/*.png` e `baseline_4.0/` permanecem **100% intactos** conforme exigido por `validation/check_kit.py`. Todos os resultados verificados estão registrados com evidências em `TRACEABILITY_5.1.csv`.

---

## 2. Portões de Release — Estado Real

| Portão | Status | Evidência Real |
|---|---|---|
| Integridade do Kit 5.1 (`check_kit`, `test_contracts51`, `test_negative_gates51`) | **PASS** | 152 ACs, 36/36 contratos, 11/11 portões negativos rejeitados |
| Compilação Release x64 (`-warnaserror`) | **PASS** | 0 erros, 0 avisos, `IGNITE.exe` + `Ignite.AdminBroker.exe` (`5.1.0.0`) |
| Suíte xUnit (Unit + Integration + Security/Fault Injection) | **PASS** | 73/73 PASS (43 Unit, 16 Integration, 14 Security) |
| Dependências & Drivers de Kernel | **PASS** | 0 CVEs NuGet diretas/transitivas; `FORBIDDEN_DRIVERS=0`; SBOM CycloneDX 1.5 gerado (`reports/SBOM_5.1.cdx.json`) |
| Auditoria Independente de Segurança & Código 5.1 | **PASS** | 19/19 achados (3C, 7H, 6M, 3L) remediados e cobertos por testes |
| Auditoria Visual + Telemetria Real (16 telas, AMD OD8, WMI SMART, ETW FPS) | **PASS** | 16 PNGs capturados e verificados (`ignite51_01..16.png`); GPU `64 °C`, SSD `40 °C`, HDD `35 °C`, ETW `RC=0` |
| Instalador Windows (`Inno Setup 6.7.3`) & Portátil | **PASS** | `IGNITE_Setup_x64.exe` (`47,39 MB`, `5.1.0.0`) e `IGNITE_v5.1.0-dev_Portable_win-x64.zip` (`63,02 MB`) |
| **Assinatura Authenticode Comercial (EV/OV / Trusted Signing)** | **BLOCKED** | Certificado comercial do publicador não fornecido neste ambiente. Binários identificados honestamente como não assinados (`-dev`). |
| **Pacote Oficial Assinado do ClamAV + Revisão Legal GPLv2** | **BLOCKED** | ClamAV não empacotado no instalador; `ClamAvEngineService` exige manifesto assinado + SHA-256 oficial + revisão GPLv2 antes de habilitar download/staging público. |
| **Homologação em VM Limpa (EICAR, DISM/SFC/CHKDSK reais, Upgrade 4.0→5.1, Reboot)** | **BLOCKED** | Operações destrutivas/EICAR não executadas no computador pessoal do usuário por regra de segurança; requer VM Windows limpa isolada. |
| **Benchmarks PresentMon em `>= 5` Jogos Reais & Matriz Intel/NVIDIA/ARM64** | **BLOCKED** | Host atual é desktop AMD x64; matriz física multi-fabricante e pares de jogos competitivos ao vivo pendentes em bancada. |

---

## 3. Artefatos Físicos Gerados e Verificados

- Instalador Windows x64: `artifacts/installer/IGNITE_Setup_x64.exe` (`5.1.0.0`, `49.689.628 bytes` / `47,39 MB`)
- Pacote Portátil x64: `artifacts/IGNITE_v5.1.0-dev_Portable_win-x64.zip` (`66.085.124 bytes` / `63,02 MB`)
- Executáveis publicados: `artifacts/publish/win-x64/IGNITE.exe` e `artifacts/publish/win-x64/Ignite.AdminBroker.exe` (`5.1.0.0`)
- Pacote Consolidado Autocontido: `artifacts/IGNITE_v5.1.0-dev_ENTREGA_COMPLETA.zip` (validado em pasta limpa extraída)
- Manifesto de Hashes: `artifacts/SHA256SUMS_5.1.txt`
- SBOM CycloneDX 1.5: `reports/SBOM_5.1.cdx.json`
- Relatórios: `reports/AUDIT_FINDINGS.md`, `reports/TEST_RESULTS.md`, `reports/RELEASE_EVIDENCE.md`, `reports/SCORECARD_5.1.md`, `TRACEABILITY_5.1.csv`
- Capturas Reais (16 telas): `reports/screenshots/ignite51_01_home_purple.png` … `ignite51_16_f30_postinfection.png`
