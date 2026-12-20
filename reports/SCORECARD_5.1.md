# IGNITE 5.1 — SCORECARD FINAL E COMPARATIVO EVOLUTIVO

**Data**: 2026-12-18  
**Versão**: `IGNITE 5.1.0-dev`  
**Status de Liberação**: **`DEV / RELEASE_BLOCKED`** (bloqueios 100% externos — assinatura comercial, ClamAV oficial/GPLv2, VM limpa e matriz multi-hardware)

---

## 1. Separação Obrigatória de Maturidade

| Eixo de Maturidade | Nota (0–10) | Classificação | Justificativa com Evidências |
|---|---:|---|---|
| **Maturidade da Especificação** | **9,8 / 10** | Completa | Kit 5.1 validado integralmente (`check_kit.py`: 152 AC, 94 actions, 161 sources, 30 modules, 36/36 contratos, 11/11 negative gates). |
| **Maturidade da Implementação** | **9,3 / 10** | Funcional e Auditada | 30 módulos C#/WPF/.NET 10 reais, 19 ops tipadas no AdminBroker, `73/73` xUnit PASS (`-warnaserror`), `19/19` achados da auditoria independente remediados, telemetria real AMD RX 6650 XT (`64 °C`), SSD (`40 °C`), ETW DXGI FPS (`RC=0`), 16 telas capturadas. |
| **Prontidão para Distribuição Pública** | **6,2 / 10** | `RELEASE_BLOCKED` | Instalador Inno Setup `5.1.0.0`, portátil e ZIP consolidado validados com SHA-256 e SBOM, porém bloqueados para distribuição pública por ausência de certificado Authenticode comercial, pacote assinado do ClamAV + revisão GPLv2 e testes em VM limpa/multi-hardware. |

---

## 2. Scorecard Detalhado por Dimensão (0–10)

| Dimensão | Nota 4.0 | Nota 5.1 | Evidência Comprovada & Pendências Residuais |
|---|---:|---:|---|
| **Arquitetura** | 9,2 | **9,5** | Separação limpa UI não-elevada vs `Ignite.AdminBroker` (19 ops tipadas), lock global de manutenção por arquivo exclusivo do SO (`C-02`), SQLite WAL com SHA-256 e Online Backup API, zero drivers de kernel. |
| **Qualidade do Código** | 9,0 | **9,4** | Compilação Release `-warnaserror` com `0` avisos e `0` erros; `19/19` achados da auditoria independente corrigidos; zero código morto ou stub simulado nos 30 módulos. |
| **Interface & Usabilidade** | 9,0 | **9,4** | 10 áreas + Configurações, 30 módulos, 4 temas funcionais (Roxo, Escuro, Claro, Alto Contraste), emblema transparente nítido, `WrapCellTextStyle` eliminando cortes em tabelas, grade 3×3 acima da dobra na Home (`16/16` PNGs verificados). |
| **Animações & Microinterações** | 8,8 | **9,0** | Transições leves respeitando acessibilidade do Windows e Alto Contraste; Splash curto sem atraso artificial (`AC107`). |
| **Funcionalidades (Cobertura Real)** | 9,0 | **9,4** | 127/152 ACs `PASS` comprovados em código/execução real (incluindo GPU AMD OD8, FPS ETW nativo sem injeção, WMI SMART SSD/HDD, cofre AES-256-GCM/DPAPI + deleção por handle `C-01`, DISM->SFC com `CBS.log` offset, CHKDSK, pós-infecção e Debloat HKCU real). |
| **Desempenho & Overhead** | 9,1 | **8,9** | Bandeja excelente (`0,10–0,17%` CPU, `66–70 MB` WS). UI aberta em idle mediu `3,36–3,43%` CPU (`115–117 MB` WS) pelo refresh de conflitos a cada 2s na Home — estável sem leak, mas merece debounce de 10s na `5.1.1`. |
| **Segurança** | 9,2 | **9,6** | Zero TOCTOU no cofre (`CreateFileW` exclusivo + `SetFileInformationByHandle`), zero split-brain no lock (`FileShare.None`), CVD 512B + manifesto assinado fail-closed no ClamAV, 0 CVEs NuGet, `FORBIDDEN_DRIVERS=0`, 14/14 testes adversariais PASS. |
| **Compatibilidade** | 8,2 | **8,6** | Confirmado ao vivo em Windows x64 + AMD RDNA2 + SATA SSD/HDD; fallback seguro `N/D` para sensores/providers ausentes. Pendência: validação física Intel, NVIDIA, notebook AC/DC e ARM64. |
| **Recuperação & Resiliência** | 9,2 | **9,5** | Action Ledger SHA-256 + Compare-and-Swap rollback + SQLite Online Backup API + reconciliação idempotente de `maintenance_jobs` e `quarantine_vault_records` provada por fault injection (`AC143`). |
| **Bibliotecas & Dependências** | 9,5 | **9,6** | Dependências mínimas oficiais Microsoft/CommunityToolkit/SQLite (`0` CVEs, `packages.lock.json` em todos os projetos, SBOM CycloneDX 1.5). |
| **Testes Automatizados** | 9,0 | **9,4** | `73/73` xUnit PASS + `36/36` contratos Python + `11/11` negative gates + `16/16` capturas `--render-audit` + 2 runs `--idle-bench`. Pendência: testes E2E em VM limpa. |
| **Instalador** | 9,0 | **9,2** | `IGNITE_Setup_x64.exe` (`5.1.0.0`, Inno Setup 6.7.3) preserva `AppId` de upgrade 3.1/4.0→5.1 e preserva `%LOCALAPPDATA%\IGNITE` + Cofre de Quarentena na desinstalação (`AC144`). Pendência: teste interativo em VM limpa. |
| **Distribuição & Homologação** | 5,5 | **6,2** | Bloqueio honesto por certificado Authenticode comercial (SmartScreen/Smart App Control), pacote oficial assinado ClamAV/GPLv2 e feed HTTPS público. |
| **Documentação & Manutenibilidade** | 9,3 | **9,6** | `PLAN_5.1.md`, `TRACEABILITY_5.1.csv` (152 ACs), `AUDIT_FINDINGS.md`, `TEST_RESULTS.md`, `RELEASE_EVIDENCE.md`, `SCORECARD_5.1.md`, `SBOM_5.1.cdx.json`, `CHANGELOG.md`, `HANDOFF.md` 100% sincronizados. |

---

## 3. Pendências e Riscos Residuais (Ações do Mantenedor)

1. **Assinatura Digital Comercial**: Assinar `IGNITE.exe`, `Ignite.AdminBroker.exe` e `IGNITE_Setup_x64.exe` com certificado EV/OV ou Azure Trusted Signing + timestamp RFC 3161 (`docs/16_SIGNING.md`).
2. **Distribuição do Motor ClamAV**: Hospedar pacote oficial assinado (Ed25519/RSA-PSS + SHA-256) e concluir revisão de conformidade GPLv2 antes de habilitar instalação em produção.
3. **Homologação em VM Limpa**: Executar EICAR (`AC116`, `AC151`, `AC152`), `DISM /RestoreHealth` + `sfc /scannow`, `chkdsk /f` offline com reboot e upgrade interativo `4.0 -> 5.1` em VM descartável sem SDK.
4. **Benchmarks & Multi-Hardware**: Executar `>= 5` pares de jogos competitivos com PresentMon/ETW ao vivo e validar telemetria em Intel, NVIDIA e notebooks AC/DC.
5. **Micro-otimização `5.1.1`**: Aplicar debounce de `10s` em `InspectConflicts()` na aba `F01` para reduzir CPU da UI aberta de `~3,4%` para `< 1,5%`.
