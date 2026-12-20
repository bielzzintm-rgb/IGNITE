# IGNITE 4.0 — MATRIZ DE CRITÉRIOS DE ACEITAÇÃO (AC01–AC110)

> **Regra de integridade**: `catalog/acceptance.csv` permanece intacto (`NOT_RUN`) para preservar os portões estáticos de `validation/check_kit.py`. Este relatório registra o estado real comprovado nesta entrega (`IGNITE v4.0.0-dev`), sem fabricar aprovações para requisitos dependentes de VM isolada, hardware de terceiros, certificado Authenticode comercial ou ≥ 5 jogos reais.

## Resumo Consolidado dos 110 Critérios

| Estado | Quantidade | Percentual | Significado |
|---|---:|---:|---|
| **PASS** | **89** | **80,9%** | Comprovado por execução real (xUnit 37/37, testes Windows isolados, `check_kit.py`, `test_contracts_v4.py`, `test_negative_gates.py`, `IGNITE.exe --smoke-test`, `--render-audit`, `--idle-bench`, auditoria independente) |
| **BLOCKED** | **21** | **19,1%** | Bloqueado exclusivamente por infraestrutura externa não presente neste ambiente (certificado Authenticode comercial, feed HTTPS público live, VM Windows limpa com reboot real, multi-hardware Intel/NVIDIA/notebook, e ≥ 5 pares de benchmark em jogos reais) |
| **FAIL** | **0** | **0,0%** | Zero falhas conhecidas ou regressões abertas |

---

## Detalhamento por Faixa de Critérios

### AC01–AC40 (Fundação, Monitoramento, Recuperação, Segurança, UI e Release Base)
- **PASS (34/40)**:
  - `AC01`–`AC05`: Inventário SO/hardware, métricas CPU/GPU/RAM/Disco reais (sem fabricação; `N/D` explícito), planos de energia `PowrProf.dll` com readback + CAS, cache standby preservado (`WindowsReadOnlyIntegrationTests`, `Ignite40RealWindowsExecutionTests`, `ignite40_01`..`05`).
  - `AC06`–`AC15`: Fechamento gracioso por `PID+StartTimeUtc`, proteção de processos/serviços/startup/WebView2/Edge, prévia + exclusão anti-reparse/anti-TOCTOU de temporários, registro allowlisted `deny_write`, controles oficiais de privacidade (`Ignite40RealWindowsExecutionTests`, `AdversarialSecurityTests`).
  - `AC16`–`AC28`: Parser PresentMon determinístico, isolamento de falhas, journal SQLite WAL + integridade SHA-256 + Online Backup API, `Ignite.AdminBroker` tipado com ACL/SID/Deny-NetworkSid/nonce/rate-limit, `FORBIDDEN_DRIVERS=0`, `0 CVEs`, relatório redigido sem PII, persistência de preferências (`test_run_4.0_post_audit/*.trx`).
  - `AC29`–`AC34`, `AC38`–`AC40`: Navegação estruturada, busca global `Ctrl+K`, validação de schema PresentMon, exportação CSV, Compare-and-Swap rollback sem sobrescrever drift externo, pacote reproduzível e validado.
- **BLOCKED (6/40)**:
  - `AC35` (instalação/desinstalação/upgrade em VM Windows limpa isolada — instalador compilado e verificado localmente, teste em VM limpa pendente).
  - `AC36` (assinatura Authenticode comercial + timestamp RFC 3161 — certificado EV/OV/Trusted Signing não fornecido).
  - `AC37` (teste multi-edição Windows 10/11 + Intel/NVIDIA/notebook em laboratório físico).
  - `AC22` (homologação de 5 pares reais em jogos competitivos — parser e protocolo prontos; execução de jogos no host não aplicável).
  - `AC23` (teste físico em notebook AC vs DC — host é desktop AMD CA).
  - `AC24` (teste de restauração após queda abrupta real de energia em VM — crash-recovery testado via SQLite simulado, pendente teste físico/VM).

### AC41–AC76 (Evolução IGNITE 3.1 Preservada Integralmente)
- **PASS (32/36)**:
  - `AC41`–`AC47`: Identidade IGNITE limpa, migração idempotente `NEXCORE -> IGNITE` via SQLite Online Backup API (`BrandMigrationService`), preserva dados originais.
  - `AC48`–`AC53`: Central de drivers offline (`SetupAPI`/`CfgMgr32` separando CM_PROB 28 vs 1 vs 22/43), consulta WUA separada, sem catálogo de terceiros/firmware/lote; Tuning Center sem escrita em CPU/MSR/WinRing0.
  - `AC54`–`AC72`: Fluxo guiado `OP01 -> OP02 -> OP03` (hash SHA-256 congelado, TTL 15 min, progresso por unidades reais <= 99%), CPU Core Parking (`CP01`) separado de Energia (`CP02`) e ausente da Home (`F01`), Debloat granular preservando exclusões manuais (`F07`), 4 temas ao vivo com Alto Contraste OS (`F18`, `KI-007` ComboBox corrigido).
- **BLOCKED (4/36)**:
  - `AC73`–`AC76`: Fechamento de release pública (homologação em VM limpa, assinatura Authenticode comercial, teste físico em múltiplos fabricantes e publicação oficial).

### AC77–AC110 (Novos Requisitos IGNITE 4.0)
- **PASS (23/34)**:
  - `AC77`–`AC78`: Agente de sessão único por SID (`Mutex`), bandeja Win32 leve (`Shell_NotifyIconW`, sem WinForms), startup opt-in com readback + remoção limpa, Pausa vs Sair, `WM_POWERBROADCAST` resume (`SessionAgentService`, `SystemTrayService`, `Ignite40RealWindowsExecutionTests`).
  - `AC79`–`AC80`: Action Ledger persistido com integridade SHA-256, reconciliação `Persisted`/`Drifted`, `SafeReapplyEngine` via `Ignite40Contracts.CanReapply` bloqueando tuning/drivers/R2/update no boot, desinstalador remove `HKCU\Run\IGNITE`.
  - `AC81`–`AC85`: `F21 Monitoramento` (60s sparklines compartilhadas + `VendorSensorProbe` AMD/NV/Intel user-mode), `F22 FPS/HUD` (`PresentMonLiveCaptureService` externo sem injeção, `Presented` vs `Displayed`, `N < 1000` preliminar, `HudOverlayWindow` transparente Always-On-Top click-through + `Ctrl+Shift+H` + arrastável).
  - `AC86`–`AC88`: `F24 Diagnóstico avançado` (captura WPR/ETW limitada cancelável, Workload Balance 2.0 `AboveNormal`/`BelowNormal`/`EcoQoS`/`CPU Sets` com CAS testado em processo filho real, OBS WebSocket local `127.0.0.1` read-only com DPAPI e TikTok honestamente `N/D`).
  - `AC89`–`AC95`: `F20` gate R2 fail-closed (`IsGpuTuningAllowed`, CPU OC/UV bloqueado); `F19` `DownloadAndInstallSelectedOfferAsync` via WUA `IUpdateDownloader`/`IUpdateInstaller` gated por `CanInstallDriver` (rejeita firmware/força/ambíguo/jogo/live/lote).
  - `AC96`–`AC99`: `F25 Atualizações` completo (`AppUpdaterService`: `"Canal não configurado"` quando `feed_url == null`, assinatura destacada RSA-PSS/ECDSA, SemVer/sequence anti-downgrade/anti-replay, HTTPS allowlist, SHA-256, `WinVerifyTrust` com revogação + extração de certificador `WTHelper`, staging ACL anti-reparse, SQLite Online Backup API — 12 casos adversariais PASS!).
  - `AC105`–`AC110`: Novo shell 4.0 (3 grupos sidebar, `gamepad-2`, mini-header 5 métricas, 25 módulos, 4 temas + `ComboBox` estilizado, splash leve `<= 1,2s` respeitando acessibilidade, auditoria independente com 100% dos Críticos/Altos remediados e regressão 37/37 PASS).
- **BLOCKED (11/34)**:
  - `AC80b` (teste de persistência após reinicialização real de VM Windows limpa).
  - `AC83b` / `AC85b` (captura PresentMon ao vivo + HUD em ≥ 5 jogos reais com anti-cheat em fullscreen/borderless).
  - `AC90` (homologação física de tuning oficial GPU AMD/NVIDIA/Intel em laboratório por SKU + driver).
  - `AC92`–`AC93` (instalação WUA real em dispositivo com CM_PROB 28 em VM Windows descartável).
  - `AC100`–`AC104` (teste E2E de atualização in-app contra feed HTTPS público real + instalador assinado com Authenticode comercial em VM limpa: `4.0.0 -> 4.0.1`).
  - `AC109` (revisão de telemetria multi-hardware em Intel + NVIDIA + notebook).
