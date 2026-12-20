# IGNITE 4.0 — DECISÕES TÉCNICAS E ARQUITETURAIS

## DEC-001 — Preservação dos Portões Estáticos do Kit 4.0
- **Decisão**: Manter `catalog/actions.json` (`approved: false`, `automatic: false`), `catalog/acceptance.csv` (110 linhas `NOT_RUN`), `catalog/*_policy.json`, `assets/*.png` (22 PNGs) e `baseline_3.1/` intactos.
- **Motivo**: `validation/check_kit.py` e `validation/test_negative_gates.py` exigem esses invariantes estáticos. Toda política de execução runtime em desenvolvimento/homologação, bem como resultados de testes, matriz dos 110 ACs e screenshots reais renderizados ficam em `src/`, `reports/` e `reports/screenshots/`.

## DEC-002 — Bandeja do Sistema em Win32 Puro (`Shell_NotifyIconW`) sem WinForms
- **Decisão**: Implementar o ícone na bandeja do sistema (`F23`) diretamente com Win32 P/Invoke `Shell_NotifyIconW` + `HwndSource` + `ContextMenu` WPF nativo, sem habilitar `<UseWindowsForms>true</UseWindowsForms>`.
- **Motivo**: Evita carregar `System.Windows.Forms.dll` + `System.Drawing.Common` (~15–25 MB de Working Set adicional), contribuindo diretamente para a meta de memória `<= 150 MB` WS da UI aberta e `<= 60 MB` Private em modo bandeja.

## DEC-003 — Separação Segura entre Código de Produção Real e Escopo Isolado de Testes no Host
- **Decisão**: Implementar 100% dos handlers reais Win32/PowrProf/WUA/Registry/Process/Updater em C# com validação estrita, confirmação explícita, journal-before-write, readback e Compare-and-Swap rollback. Nos testes automatizados no host do usuário, executar mutações reais somente sobre alvos isolados (bancos SQLite temporários, pastas temporárias, subchaves `HKCU\Software\IGNITE\TestSandbox\*`, processos filhos descartáveis e servidor HTTP local com chaves Ed25519/RSA de teste), nunca alterando drivers, apps, planos de energia ou serviços reais do host sem ação explícita do usuário.
- **Motivo**: Cumpre simultaneamente a exigência de execução real (P0) e a regra absoluta de nunca causar alterações destrutivas na máquina hospedeira (`AGENTS.md`, `IGNITE_PROMPT_EXECUCAO_AUDITADA_v4.0.md`).

## DEC-004 — Migração e Backup Consistente via SQLite Online Backup API
- **Decisão**: Substituir cópia bruta de arquivos `.db`/`-wal`/`-shm` por `SqliteConnection.BackupDatabase` (`RecoveryJournalStore.BackupDatabaseTo`), usada tanto na migração legado (`BrandMigrationService`) quanto no pré-update (`F25`) e backup de recuperação (`F17`).
- **Motivo**: Elimina risco de corrupção por WAL parcial em uso concorrente (`docs/01_AUDITORIA_DOSSIE.md`, `AC97`).

## DEC-005 — Sensores de GPU Sem Driver de Kernel via Carregamento Seguro System32
- **Decisão**: Ler temperatura/clock/capacidade de GPU consultando exclusivamente DLLs oficiais do fabricante já presentes no diretório de sistema (`LoadLibraryExW` com `LOAD_LIBRARY_SEARCH_SYSTEM32` para `nvml.dll`, `amdadlx64.dll` / `atiadlxx.dll`, Intel ControlLib), sem distribuir binários proprietários e sem qualquer driver de kernel (`WinRing0`, `PawnIO`). Quando ausente ou não suportado, retornar `N/D` explícito.
- **Motivo**: Mantém `FORBIDDEN_DRIVERS=0`, evita DLL hijacking e fornece dados reais em hardware suportado.

## DEC-006 — Atualizador In-App (`F25`) Criptograficamente Completo e Fail-Closed Sem Feed Público
- **Decisão**: Implementar integralmente `AppUpdaterService` (verificação Ed25519/RSA sobre os bytes exatos do manifesto, SemVer, sequência monotônica, HTTPS allowlist, SHA-256 + tamanho, `WinVerifyTrust` + publicador, staging ACL per-user, backup SQLite). Com `feed_url == null` em `catalog/update_policy.json`, a UI exibe `"Canal não configurado"` sem erro enganoso; a suíte adversarial valida os 10+ cenários com fixtures criptográficos reais em HTTP local.
- **Motivo**: Comprova engenharia completa de `F25` sem fabricar endpoint público ou certificado.
