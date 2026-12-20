# IGNITE 6.0 — Decisões de Curadoria de Fontes (`SOURCE_DECISIONS.md`)

- **Data da curadoria**: 2026-12-19
- **Conformidade**: `docs/16_AUDITORIA_ANEXOS.md`, `docs/17_REGISTRO_ENERGIA_REFERENCIAS.md`, `docs/22_INGESTAO_FONTES_E_ANEXOS.md`, `docs/24_GATE_EVIDENCIAS_E_AUDITORIA.md`, critérios `SRC6-01`..`SRC6-17`.
- **Isolamento (`SRC6-02`, `SRC6-16`)**: `Pack Lite Xerife Tech.exe` e `Windows10DebloaterGUI.ps1` permaneceram estritamente em laboratório isolado fora do repositório Git e fora dos artefatos de distribuição. Nenhum executável ou script foi executado.

---

## 1. Resumo das 9 Fontes Auditadas

| ID | Tipo | Estado Real | Decisão Geral | Mapeamento IGNITE 6.0 |
|---|---|---|---|---|
| **FONTE-PACK** | `Pack Lite Xerife Tech.exe` (`5.898.794 B`, SHA-256 `18247615...ac035`) | **`BLOCKED_PASSWORD_REQUIRED`** | **BLOQUEADO** (sem senha legítima/texto fonte; 15/15 entradas cifradas) | Nenhuma ação liberada a partir do Pack; solicitado ao proprietário senha autorizada ou textos dos 4 scripts (`win.bat`, `Win10.ps1`, `Win10.psm1`, `CompactOS.cmd`). |
| **FONTE-PS1** | `Windows10DebloaterGUI.ps1` (`76.621 B`, `1.487` linhas, SHA-256 `80ebb7f0...cdbe`) | **`READ_STATIC`** | **CONCEITO PARCIAL** (inventário/seleção granular) / **REJEITADO** (`Remove-All`, `Remove-Keys`, OneDrive, PDF, serviços críticos) | Conceito de seleção individual portado nativamente em C# (`F07`/`F08`/`F12`, `AC213–AC223`); zero execução/importação de PS1. |
| **FONTE-YT-01** | `3CD-_-XQEfk` (`HSRoficial`, 11:32) | **`READ_STATIC`** (host-verificado em `youtube.com`) | `SvcHostSplitThresholdInKB` → **DIAGNÓSTICO SOMENTE LEITURA** (`system.svchost.inspect`); Pagefile manual e ISLC Standby Purge + 0.50ms → **REJEITADOS** (`AC05`, `AC235–AC236`) | Implementado diagnóstico somente leitura em Sistema (`F09`/`F16`) explicando isolamento de falhas; escrita bloqueada em produção. |
| **FONTE-YT-02** | `ss3zyXrv1NU` (`HSRoficial`, 09:32) | **`READ_STATIC`** (host-verificado em `youtube.com`) | `KeyboardDataQueueSize` / `MouseDataQueueSize` → **REJEITADO** | Reduzir fila de buffer kernel não reduz latência de polling USB HID e provoca perda de cliques/teclas sob carga (`AC11`, `AC172`). |
| **FONTE-YT-03** | `DWH3-pnRE1k` (`HSRoficial`, 11:22) | **`READ_STATIC`** (host-verificado em `youtube.com`) | Serviços críticos (`DiagTrack`, `DPS`, `wisvc`, `WbioSrvc`) → **REJEITADOS**; serviços opcionais contextuais (`MapsBroker`, `SysMain`, terceiros) → **CANDIDATO SELETIVO** (`F08`, `AC213–AC221`) | Inventário completo SCM em Debloat > Serviços; nunca converte `Desativado` em `Manual`; nunca desativa serviços protegidos. |
| **FONTE-YT-04** | `JFeSR2LWmsk` (`TheLite`, 20:18) | **`READ_STATIC`** (host-verificado em `youtube.com`) | Utilitário opaco `EXM Free V4`, `Windows Update Blocker`, desativação global de Memory Compression, remoção cega de Edge/Store → **REJEITADOS** | Conceitos seguros (limpeza temporários `F11`, inicialização `F06`, plano nativo `CP02`) já implementados via APIs nativas Windows. |
| **FONTE-YT-05** | `5REm6GPZRHk` (`Malazia`, 17:15) | **`READ_STATIC`** (host-verificado em `youtube.com`) | `bcdedit` timers, `GlobalTimerResolutionRequests`, `MSI Utility` GPU IRQ High, `.cmd` externo (alerta Defender) → **REJEITADOS** (`docs/17`) | Conceito seguro de redução de prioridade em fundo já coberto em Workload Balance 2.0 (`BelowNormal`/EcoQoS/CPU Sets, nunca `High`/`Realtime`, nunca anti-cheat). |
| **FONTE-YT-06** | `GPZjUsXD5HU` (`HSRoficial`, 12:33) | **`READ_STATIC`** (host-verificado em `youtube.com`) | Conceito `Raphire/Win11Debloat` modo personalizado (seleção individual AppX + preferências documentadas HKCU + ponto de restauração) → **CANDIDATO NATIVO C#** | Implementado via inventário nativo por categoria (`F07`/`F09`/`F12`, `AC223`), sem executar `Run.bat`/PS1. |
| **FONTE-YT-07** | `r9f6yRrXZgk` (`HSRoficial`, 11:57) | **`READ_STATIC`** (host-verificado em `youtube.com`) | `EnablePreemption=0`, `Win32PrioritySeparation`, `IRQ8/16Priority`, `RMHdcpKeyglobZero=1`, MMCSS arbitrário → **REJEITADOS** | Quebra estabilidade WDDM/OBS/TikTok LIVE Studio e DRM/HDCP; `IRQ8Priority` é mito NT legado sem efeito moderno. |

---

## 2. Insumos Solicitados ao Proprietário (Bloqueios Remanescentes de Fonte)

1. **`FONTE-PACK` (`BLOCKED_PASSWORD_REQUIRED`)**: Para auditar estaticamente `AutoPlay/Docs/win.bat`, `Win10.ps1`, `Win10.psm1` e `CompactOS.cmd`, forneça os quatro scripts em formato texto puro (`.txt`) ou a senha legítima autorizada. O restante do IGNITE 6.0 prossegue de forma independente sem aguardar este bloqueio (`SRC6-17`).
