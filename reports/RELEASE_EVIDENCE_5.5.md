# IGNITE 5.5 — Relatório de Evidências de Release e Decisão de Homologação

- **Produto**: IGNITE — Windows Performance & Health Engine
- **Versão**: `5.5.0-dev` (`FileVersion = 5.5.0.0`, `ProductVersion = 5.5.0-dev`)
- **Data da geração**: 2026-12-18
- **Classificação oficial de release**: **`DEV / RELEASE_BLOCKED`** (Versão de Desenvolvimento / Candidata a Homologação — **NÃO aprovada para distribuição pública comercial**)

---

## 1. Artefatos Físicos Produzidos e Verificados

Todos os artefatos abaixo existem fisicamente em `artifacts/` e `reports/`, com hashes registrados em `artifacts/SHA256SUMS_5.5.txt`:

| Artefato | Caminho | Tamanho | Versão / Validação | SHA-256 |
|---|---|---|---|---|
| **Instalador Windows x64** | `artifacts/installer/IGNITE_Setup_x64.exe` | 49.846.472 bytes (47,5 MB) | `FileVersion = 5.5.0.0`, Inno Setup `6.7.3`, **não assinado** | `E2939D340B5CACE254B32BD056EFC7291AE2845D8F0110DB3EA335AA8B50EB9D` |
| **Pacote Portátil x64** | `artifacts/IGNITE_v5.5.0-dev_Portable_win-x64.zip` | 66.296.147 bytes (63,2 MB) | `455` arquivos (`IGNITE.exe`, `Ignite.AdminBroker.exe`, 27 `catalog/*.json`, `LICENSE.txt`), `0` `.sys` | `FAFF895BC48B8EE075CF824DAFB0D68DF59DA87650A6786A1F29163F1DF7B981` |
| **Binário Principal** | `artifacts/publish/win-x64/IGNITE.exe` | Self-contained `.NET 10.0` `win-x64` | `FileVersion = 5.5.0.0`, `--render-audit` (20 PNGs), `--idle-bench` (2 runs) | Listado em `SHA256SUMS_5.5.txt` |
| **AdminBroker Privilegiado** | `artifacts/publish/win-x64/Ignite.AdminBroker.exe` | Self-contained `.NET 10.0` `win-x64` | `v5.5.0 \| Protocol=1 \| AllowlistedOps=30 \| Mode=TypedVerifiedDispatch` | Listado em `SHA256SUMS_5.5.txt` |
| **Entrega Consolidada Autocontida** | `artifacts/IGNITE_v5.5.0-dev_ENTREGA_COMPLETA.zip` | Código + Kit 5.5 + Relatórios + Capturas + Setup + Portátil | Validado por extração em pasta limpa | Listado em `SHA256SUMS_5.5.txt` |
| **Matriz de Rastreabilidade (227 critérios)** | `TRACEABILITY_5.5.csv` | 212 ACs do kit + 15 critérios complementares P0 | `0 FAIL`, separação honesta `PASS` vs `BLOCKED` | Listado em `SHA256SUMS_5.5.txt` |
| **SBOM CycloneDX 1.5** | `reports/SBOM_5.5.cdx.json` | Todos os pacotes NuGet + Lucide v0.475.0 (ISC) + 0 drivers kernel | `0` vulnerabilidades diretas/transitivas | Listado em `SHA256SUMS_5.5.txt` |
| **Capturas Reais da Interface** | `reports/screenshots/ignite55_01..20_*.png` | 20 PNGs reais (4 temas + 16 telas funcionais) | Inspecionadas visualmente | — |

---

## 2. Motivos Objetivos do Bloqueio para Distribuição Pública (`RELEASE_BLOCKED`)

Em cumprimento estrito aos documentos `docs/16_SIGNING.md`, `docs/20_DELIVERY_GATE.md`, `docs/33_RELEASE_CLOSURE.md` e à skill `.agents/skills/ignite-release-gate/SKILL.md`, a distribuição pública permanece **BLOQUEADA** exclusivamente por dependências externas de infraestrutura, assinatura e bancada de testes (zero defeitos abertos de código):

1. **Assinatura Digital Authenticode e Smart App Control (`AC36`, `AC104`, `AC212`)**: Ausência de certificado comercial de Code Signing (EV/OV ou Trusted Signing) e `SignTool` no host. O build é entregue explicitamente como `5.5.0-dev` não assinado; nenhum certificado fictício ou bypass de SmartScreen foi utilizado.
2. **Infraestrutura Pública HTTPS Assinada (`AC121`, `AC122`, `AC188`, `AC212`)**: Ainda não há domínios HTTPS oficiais provisionados com chaves criptográficas de produção para:
   - Feed de atualização do aplicativo (`F25`),
   - Feed curado de drivers assinados (`DR06`, chave separada),
   - Feed de engines sob demanda (ClamAV/YARA-X/MSERT) + parecer jurídico formal de redistribuição GPLv2 caso se deseje empacotar o ClamAV.
3. **Homologação em VM Windows Limpa (`AC24`, `AC127–AC129`, `AC140`, `AC147`, `AC150–AC152`, `AC160–AC162`, `AC184`, `AC193–AC195`, `DEB-SAFE-03..05`, `UX-PROGRESS-06`)**: Testes destrutivos/mutáveis (instalação limpa sem SDK, upgrade `5.1 -> 5.5`, desinstalação preservando Cofre, detecção EICAR em VM autorizada, DISM/SFC com alteração real, aplicação + rollback CAS de DNS/serviços/INF após reinicialização e queda abrupta) não foram executados no PC pessoal do usuário por regra explícita de segurança.
4. **Matriz Multi-Hardware e Benchmarks em Jogos (`AC22`, `AC23`, `AC93`, `AC94`, `AC173`, `AC183`, `AC185`, `AC204–AC206`)**:
   - Bancada atual cobre desktop Windows 11 Pro x64 AMD Ryzen 5 2600 + RX 6650 XT (CA).
   - Pendente validação em notebook AC/DC, Intel CPU, NVIDIA GPU, Windows 10 22H2, ARM64, >= 5 pares A/B/C/D com PresentMon ao vivo em jogos + OBS/TikTok LIVE Studio e logs prolongados comparados ao Monitor de Desempenho (`MAE <= 3pp`).

---

## 3. Procedimento para Promoção a Release Público (`5.5.0`)

1. Provisionar certificado Authenticode comercial e assinar `IGNITE.exe`, `Ignite.AdminBroker.exe` e `IGNITE_Setup_x64.exe` via `signtool sign /fd SHA256 /tr <RFC3161_TSA> /td SHA256`.
2. Provisionar endpoints HTTPS de produção com chaves Ed25519/RSA distintas para App Update, Curated Driver Catalog e Security Engine Manifest.
3. Executar a bateria de testes de mutação em VM Windows 10/11 limpa (instalação, upgrade, EICAR, DNS CAS, serviços CAS, CPU Boost após reboot, DISM/SFC, desinstalação).
4. Executar a matriz multi-hardware e os 5 pares A/B/C/D de jogos + live com PresentMon e atualizar `TRACEABILITY_5.5.csv` com as evidências coletadas.
