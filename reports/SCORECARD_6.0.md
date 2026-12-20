# IGNITE 6.0 (Revisão Fontes) — Scorecard Oficial (Seção 15)

- **Versão:** `IGNITE 6.0.0-dev`
- **Classificação de liberação:** **`DEV / RELEASE_BLOCKED`** (pronto para avaliação técnica e testes controlados; **NÃO aprovado para distribuição pública** enquanto persistirem os bloqueios de assinatura, feeds HTTPS públicos, VM limpa e benchmarks reais)
- **Regra de honestidade:** Nenhuma nota substitui evidência real; dimensões dependentes de laboratório externo ausente são classificadas como **`NÃO AVALIADO`** ou limitadas proporcionalmente.

## 1. Notas por Dimensão (0 a 10)

| Dimensão | Nota (0–10) | Status | Evidência objetiva e justificativa |
|---|---:|---|---|
| **Arquitetura** | **9,3 / 10** | Aprovado | Separação estrita UI (`asInvoker`) vs `Ignite.AdminBroker` (36 ops tipadas via Named Pipe + ACL), contratos puros 1:1 em `Nexcore.Core`, persistência SQLite WAL com SHA-256, zero Electron e zero drivers de kernel (`FORBIDDEN_DRIVERS=0`). |
| **Funcionalidades** | **8,8 / 10** | Aprovado (com bloqueios externos) | Todos os 32 módulos (`F01–F32`) e ações seguras 3.1/4.0/5.1/5.5/6.0 implementados com backends reais (296 serviços SCM, PowrProf + comparador Quick CPU, catálogo independente 0-WUA, Hibernação R2, SvcHost read-only, DNS, Saúde/ClamAV/Quarentena, HUD ETW, Atualizador ECDSA + GitHub Actions). Limitado por feeds externos não provisionados e Pack Lite criptografado. |
| **Efetividade das ações** | **8,2 / 10** | Parcial (host único) | Mutações seguras comprovadas com readback independente e rollback CAS (HKCU Startup, Workload Rules, Quarentena AES-GCM, SQLite Online Backup, Servidor Update loopback ECDSA). Mutações destrutivas/sistema (Hibernação, serviços SCM em lote, instalação de driver `.inf`, SFC/DISM repair) permanecem corretamente bloqueadas ou aguardam teste em VM Windows limpa. |
| **Compatibilidade** | **8,4 / 10** | Aprovado (Host + VM Limpa + 18 perfis) | Validado ao vivo em **2 ambientes Windows reais**: Host físico (`Win11 Pro 26H2 Build 26300`, AMD Ryzen 5 2600 + RX 6650 XT, 2 monitores) **E** **VM limpa real isolada sem SDK .NET no Windows Sandbox (`Win11 Enterprise 24H2 Build 26100`, 4 GB RAM, offline)** com **`6/6 PASS`** (instalação silenciosa, Broker `--self-check`, `--compat-audit` com degradação graciosa sem sensores, upgrade in-place preservando journal SQLite e desinstalação limpa) + **18 perfis** em `CompatibilityMatrixTests` (`148/148` xUnit). Detalhes em `reports/COMPATIBILITY_REPORT_6.0.md`. Pendente apenas hardware físico externo (Intel/NVIDIA/Notebook bateria/Win10 LTSC/ARM64). |
| **Desempenho** | **8,5 / 10** (app) / **NÃO AVALIADO** (jogos) | Parcial | Overhead real do app medido em 2 rodadas (`--idle-bench`): bandeja em segundo plano **`0,55%–0,60% CPU` e `81–83 MB WS`**, UI ociosa `2,02%–2,87% CPU` e `RenderP95 = 26,0–26,5 ms`. Benchmarks reais em jogos (Protocolo A/B/C/D e jogo + TikTok LIVE Studio) ainda **NÃO EXECUTADOS**. |
| **Drivers** | **8,7 / 10** | Parcial (feed externo pendente) | Arquitetura independente `DR6-01..08` completa e comprovada (`WuaInvocationsDuringScan == 0` na rota padrão, 219 dispositivos PnP offline reais, verificação criptográfica `WTD_CHOICE_CATALOG` de `.inf/.cat` + bloqueio de classes críticas). Falta servidor HTTPS assinado de catálogo de drivers do fabricante/proprietário. |
| **Debloat** | **9,2 / 10** | Aprovado | Inventário completo de **296 serviços Windows reais**, 5 classificações honestas, bloqueio rígido `Disabled -> Manual` (`AC218`), proteção de serviços críticos/anti-cheat/Store/Xbox/segurança, exclusões manuais preservadas, revalidação anti-TOCTOU e CAS restore com `DelayedAutoStart`. |
| **Segurança** | **9,4 / 10** | Aprovado (pré-assinatura) | Auditoria independente executada com **14/14 achados (4 P0, 5 P1, 5 P2) corrigidos e travados por testes de regressão** (`59/59` testes adversariais PASS), `0` CVEs NuGet, `0` drivers vulneráveis, zero escrita em `SvcHostSplitThresholdInKB`, zero execução de `Pack Lite`/`Windows10DebloaterGUI.ps1`. |
| **Estabilidade** | **9,0 / 10** | Aprovado (host dev) | `135/135` testes xUnit sem travamentos ou falhas, `23/23` telas renderizadas em sequência sem exceção (`EXIT=0`), `0` crashes em 2 rodadas de `--idle-bench`, pipes assíncronos sem deadlock em `powercfg.exe` e disposição completa de handles Win32/SCM/EventLog. |
| **Interface** | **9,1 / 10** | Aprovado | 4 temas (Roxo, Escuro, Claro, Alto Contraste P&B), loader global persistente inferior esquerdo, português simples nos rótulos primários, modo compacto responsivo `900×700` (`68 DIP`) verificado visualmente sem recortes nem sobreposições. |
| **Qualidade do código** | **9,3 / 10** | Aprovado | `dotnet build -c Release -warnaserror` com `0` avisos e `0` erros em 12 projetos, analisadores .NET 10 ativos, contratos determinísticos puros, cobertura unitária/segurança/integração sólida (`148` testes PASS). |
| **Prontidão para distribuição** | **5,5 / 10** | **BLOCKED (DEV)** | Executável `win-x64`, instalador Inno Setup `6.0.0.0` (validado em **VM limpa real Windows Sandbox sem SDK**: install/upgrade/uninstall `6/6 PASS`), versão portátil, SBOM, SHA-256 e pipeline GitHub Releases prontos; **BLOQUEADO** para distribuição pública por ausência de certificado Authenticode comercial (SmartScreen), URLs HTTPS de produção (App/Drivers/ClamAV), benchmarks reais em jogos e hardware físico externo (Intel/NVIDIA/Notebook/Win10 LTSC/ARM64). |

## 2. Maturidade Separada
- **Maturidade da especificação (Kit 6.0 Revisão Fontes):** `9,5 / 10` (`run_60_fontes.py` PASS, `7/7` vídeos YouTube curados ao vivo + `Windows10DebloaterGUI.ps1` auditado; único insumo pendente: scripts criptografados do `Pack Lite`).
- **Maturidade da implementação:** `9,2 / 10` (código completo, auditado, compilado `-warnaserror`, `148/148` testes PASS, `23` capturas reais + validação em VM limpa real Windows Sandbox `6/6 PASS`).
- **Prontidão para distribuição pública:** `5,5 / 10` (**`DEV / RELEASE_BLOCKED`** até o fornecimento dos insumos operacionais de produção).

## 3. Pendências e Insumos Necessários do Proprietário
1. **Pack Lite Xerife Tech.exe:** senha autorizada ou cópia em texto puro dos 4 scripts (`win.bat`, `Win10.ps1`, `Win10.psm1`, `CompactOS.cmd`) para concluir `SRC6-04..05` sem quebra de criptografia.
2. **Assinatura Digital Authenticode:** certificado comercial EV/OV ou Azure Trusted Signing para assinar `IGNITE.exe`, `Ignite.AdminBroker.exe` e `IGNITE_Setup_x64.exe`.
3. **Infraestrutura de Feeds HTTPS Assinados:**
   - Repositório GitHub Releases configurado via `Ignite.ReleasePublisher` (`config/update_channel.json` + secret `IGNITE_SIGNING_PRIVATE_KEY_PEM`).
   - Servidor HTTPS e chave pública dedicada para o catálogo independente de drivers (`config/driver_catalog.json`).
   - Origem verificada dos binários ClamAV (se desejado embutir/baixar sob demanda).
4. **Hardware Físico Externo & Jogos Reais:** equipamento físico Intel/NVIDIA, notebook em bateria, Win10 LTSC 2021 / ARM64 físico e sessão de jogos reais (Protocolo A/B/C/D + TikTok LIVE Studio). *(A validação em VM limpa Windows 11 sem SDK já foi concluída com **PASS** via Windows Sandbox!)*
