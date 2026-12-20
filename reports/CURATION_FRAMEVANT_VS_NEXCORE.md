# CURATION_FRAMEVANT_VS_NEXCORE.md — Curadoria Comparativa (NEXCORE 2.2 UX Fusion)

- **Data (UTC)**: 2026-12-17
- **Referência Visual/UX analisada (somente leitura)**: `d:\Antigravity Projetos\FrameVant` (`FrameVantTheme.xaml`, `Icons.xaml`, `SparklineControl.xaml.cs`, `OptimizationWizardDialog.xaml` e 16 renders oficiais em `artifacts/audit/run-20261209-r54/renders/`)
- **Projeto Principal preservado**: `d:\Antigravity Projetos\NEXCORE` (arquitetura 8 projetos, 18 módulos + `WB01`, segurança, broker tipado, journal SQLite WAL, catálogo deny-by-default e 40 critérios de aceitação).

---

## 1. Matriz Comparativa (Pontos Fortes & Lacunas)

| Dimensão | FrameVant (Referência UX) | NEXCORE 2.1 (Estado Anterior) | Decisão de Fusão NEXCORE 2.2 |
|---|---|---|---|
| **Janela & Chrome** | Custom `WindowChrome` escuro integrado com barra superior de status, perfil e botão Atualizar | Barra de título padrão Windows + sidebar destacada | **Adotar** custom `WindowChrome` escuro integrado + barra superior com pílula de status real, busca global (`Ctrl+K`) e botões de janela customizados |
| **Iconografia** | Sistema linear vetorial `StreamGeometry` 24×24 sem emojis em sidebar, cards, botões e alertas | Apenas texto sem ícones vetoriais | **Adotar** sistema próprio de ícones lineares `StreamGeometry` 24×24 no NEXCORE (`Themes/Icons.xaml`) + barra vertical indicadora de item ativo |
| **Tela Inicial (Home)** | Hero dividido (`Seu computador` + CTA primário + 3 Quick Actions), 4 KPI cards com mini-sparkline/barra proporcional, 4 mini-cards secundários, alertas prioritários e painel de proteção | 4 KPI cards simples + 1 sparkline grande + lista de 4 bullets + barra inferior genérica | **Evoluir para Nova Home `Início`**: Score real do sistema (calculado de dados reais), resumo do PC, CPU/GPU/RAM/Disco/Temperatura (`N/D`), CTA **"Otimizar Agora"**, Quick Actions (**Modo Jogo**, **Game + Live**, **Limpeza Segura**), alertas prioritários e estado de proteção |
| **Fluxo Guiado & Loader** | Assistente passo a passo (6 etapas) com barra de etapas, revisão consolidada e hash SHA-256 | Apenas modal textual simples sem progresso percentual ou loader guiado | **Implementar Fluxo Real "Otimizar Agora" (7 etapas)** + **Loader Premium** (% real, etapa/subtarefa, ETA, checklist concluído, status de segurança, cancelamento seguro) + **Relatório Final Estruturado** (antes/depois, real/estimado/não medido) |
| **Gaming & Live** | Cards de cenário, checklist de prontidão em tempo real, detecção passiva de OBS / TikTok LIVE Studio, garantia anti-cheat explícita | Tabela genérica de 2 perfis + `WB01` separado com cor fixa | **Unificar experiência em Gaming**: 7 cenários explícitos (Competitivo, Gravação Local, Browser, Discord, TikTok Live, OBS, Personalizado) + detecção passiva de apps de live + `WB01 Workload Balance Engine` completo (CPU, GPU, RAM, VRAM, encoder, disco, temperatura, frametime, stutters, gargalo colorido) |
| **Identidade Visual & Paleta** | `#0B0E13` + acento Neon-Lime `#C5FF36` | `#0C0E13` + menta `#45E0B0` | **Adotar paleta NEXCORE 2.2** (`#0B1020`, `#121A2B`, `#182338`, `#26344D`, `#39D98A`, `#50E6A0`, `#57B8FF`, `#FFB547`, `#FF6B6B`, `#F5F7FB`, `#A8B3C7`, `#6E7B91`) — distinta do FrameVant, mais profunda e com alto contraste WCAG AA |
| **Arquitetura, Segurança & Escopo** | Foco em assistente de manutenção e tuning | 18 módulos completos (F01–F18) + `WB01`, catálogo declarativo sem payload, política `deny_write` no registro, `FrameStatistics` determinístico, `PresentMonCsvParser` A/B/C/D, 40 ACs | **Preservar 100% do núcleo NEXCORE** e corrigir os 6 defeitos detectados na revisão técnica do v2.1 |

---

## 2. Defeitos Técnicos do NEXCORE 2.1 Corrigidos na Evolução v2.2

A auditoria técnica independente sobre o commit `c3c59e5` (v2.1) identificou 6 defeitos concretos que serão corrigidos integralmente no v2.2:

1. **Perda de seleção e overhead de RAM (`209,5 MB` em 30s) no `MainViewModel`**:
   - *Causa*: `RefreshCurrentScreenView()` chamava `KpiCards.Clear()` e `DetailRows.Clear()` a cada 1,5 s, além de rodar `_journal.CheckIntegrity()` a cada tick no Dashboard/Recuperação.
   - *Correção v2.2*: atualização diferencial / somente das propriedades dinâmicas de telemetria; `DetailRows` só é recarregado sob demanda ou mudança de tela (ou atualizando valores preservando `SelectedDetailRow`); `CheckIntegrity()` cacheado e reexecutado apenas após mutação/evento de recuperação; meta `< 150 MB` Working Set validada ao vivo em 30 s.
2. **Encerramento limpo (`Exited=False` ao fechar janela)**:
   - *Causa*: `AdaptiveMonitorService` mantinha thread de espera em `Dispose()` síncrono ou `MainWindow` não encerrava o monitor imediatamente no `Closing`.
   - *Correção v2.2*: `OnClosing` dispara cancelamento imediato de `_monitor` e `_viewModel.Dispose()`, com `Application.Current.Shutdown()` garantido.
3. **Recursos do backend não conectados na UI**:
   - *Causa*: `ExecutionPlanner`, `CompareAndSwapRollbackEngine`, `PruneOlderThan`, `BenchmarkSessionService.ExportCsv`, `GamingProfileService.SaveProfiles`, `GetInterruptedOperations` e health-check do `Nexcore.AdminBroker` só rodavam em testes.
   - *Correção v2.2*: todos conectados diretamente na UI (Fluxo "Otimizar Agora" usa `ExecutionPlanner` + `RecoveryJournalStore`; F17 usa `CompareAndSwapRollbackEngine` + `PruneOlderThan` + detecção de interrompidas; F15 permite selecionar condição A/B/C/D e exportar CSV real; F13 salva perfis personalizados reais; F18/Avançado testa saúde do `Nexcore.AdminBroker`).
4. **Badge de diagnóstico em `WB01` sem binding de cor**:
   - *Correção v2.2*: `WorkloadDiagnosisColor` agora dirige cor semântica real (`PrimaryBrush` / `WarningBrush` / `ErrorBrush`).
5. **Strings estáticas imprecisas e `IsFileLocked` exclusivo**:
   - *Correção v2.2*: primeiro sample de CPU por processo exibe `N/D` (nunca `0,0%` falso); disco mostra leitura real de `DriveInfo` sem inventar saúde SMART não lida; `StorageCleanupService.IsFileLocked` checa sem travar escrita de terceiros desnecessariamente; strings estáticas substituídas por estado derivado de inspeção real.
6. **`AppId` do instalador Inno Setup (`installer/NEXCORE.iss`)**:
   - *Correção v2.2*: substituído por GUID RFC 4122 válido (`{{8D6E4A21-3C1B-4F8B-A19E-210022000022}`) e versão atualizada para `2.2.0`.

---

## 3. Navegação Oficial NEXCORE 2.2

| # | Área Principal | Módulos Internos |
|---|---|---|
| 1 | **Início** | `F01` (Nova Home: Score, Hardware, Otimizar Agora, Quick Actions, Alertas, Modo Jogo / Game + Live) |
| 2 | **Desempenho** | `F02` CPU e energia · `F03` GPU e hardware · `F04` Memória · `F05` Processos |
| 3 | **Gaming** | `F13` Perfis & Live · `WB01` Workload Balance · `F15` Benchmark · `F14` Latência e rede |
| 4 | **Otimização** | `F06` Inicialização · `F07` Debloat · `F08` Serviços · `F11` Armazenamento · `F12` Aplicativos |
| 5 | **Sistema** | `F09` Privacidade · `F10` Registro · `F16` Diagnóstico |
| 6 | **Recuperação** | `F17` Journal, Snapshots e Compare-and-Swap |
| Rodapé | **Configurações** | `F18` Tema, Movimento, Som Opt-in, Retenção, Broker |
