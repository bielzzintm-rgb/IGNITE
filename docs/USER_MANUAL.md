# IGNITE 3.1 — Manual do Usuário

> **Versão:** `3.1.0-dev` (Windows 11 / Windows 10 Enterprise LTSC 2021 x64 — Driver-Free, UI não elevada)  
> **Política de segurança:** Alterações requerem prévia, validação de compatibilidade e confirmação explícita. O IGNITE não instala drivers de kernel de monitoramento (`WinRing0`, `PawnIO`), não altera voltagens/MSR/BIOS e não desativa Windows Defender, Firewall, UAC, Windows Update ou anti-cheat.

---

## 1. Primeiros Passos e Migração Automática
- Ao abrir o `IGNITE.exe`, o aplicativo detecta automaticamente se existia uma instalação anterior do **NEXCORE** em `%LOCALAPPDATA%\NEXCORE` e copia de forma atômica e não destrutiva suas preferências (`settings.json`), perfis de jogos (`gaming_profiles.json`) e journal de recuperação para `%LOCALAPPDATA%\IGNITE`.
- A pasta original `%LOCALAPPDATA%\NEXCORE` é preservada intacta para reversão/rollback se desejar.

## 2. Navegação (9 Áreas Principais + Configurações)
Use a barra lateral esquerda ou pressione **`Ctrl+K`** para abrir a pesquisa global de funcionalidades:

1. **Início (`Visão geral`)** — Telemetria real de CPU, GPU, RAM e Disco; resumo de processos observados por janela monotônica; contagem offline de drivers ausentes; 8 ações rápidas independentes e botão **Otimizar agora**. *(Mapa e controles de estacionamento de núcleos, energia e tuning ficam separados na guia CPU.)*
2. **CPU** — Sub-abas:
   - *Visão geral CPU*: frequência, uso, topologia física/lógica e contagem real da janela de processos.
   - *Estacionamento (`CP01`)*: mapa real de núcleos lógicos via `GetSystemCpuSetInformation` (`Livre` vs `Park` vs `N/D`) e revisão isolada de `CPMINCORES`.
   - *Energia (`CP02`)*: planos nativos do Windows (`Equilibrado`, `Alto desempenho`) e prévia do perfil candidato `Máximo desempenho (CA)` (com validação de 9 portões, bateria DC intacta e sem estacionamento incluso).
   - *Overclock e tuning (`F20`)*: central somente leitura que detecta fabricante de CPU/GPU e oferece links HTTPS oficiais (AMD Ryzen Master, Intel XTU, AMD Adrenalin, NVIDIA App, Intel Graphics Software).
3. **Desempenho** — *GPU e hardware* (PDH nativo, VRAM, 3D/Encode), *Memória* (pressão real, commit, hard faults, Standby preservado) e *Processos* (identidade PID + StartTime UTC, fechamento gracioso seguro).
4. **Gaming** — *Perfis* (7 cenários opt-in incluindo Jogo Competitivo, Gravação local, Browser, Discord, TikTok LIVE Studio, OBS e Personalizado), *Carga simultânea (Workload Balance Engine)*, *Latência e rede* (ICMP explícito cancelável) e *Benchmark* (importação PresentMon CSV v1/v2 e protocolo pareado A/B/C/D com exportação CSV).
5. **Debloat** — *Debloat* (checklist granular com filtros `Personalizado`/`Diagnóstico`/`Gaming`, `Selecionar todos elegíveis` preservando exclusões manuais e revisão de plano SHA-256), *Recursos e tarefas*, *Inicialização*, *Serviços* e *Armazenamento*.
6. **Aplicativos** — Inventário unificado Win32, MSI e AppX (usuário atual) com classificação explícita (`Removível`, `Somente modificar`, `Protegido`, `Gerenciado`, `Desconhecido`). WebView2 é sempre protegido; Microsoft Edge respeita estritamente a capacidade oficial da build/região.
7. **Drivers** — *Central de drivers*, *Ausentes* (detecção 100% offline via `SetupAPI`/`CfgMgr32` separando Código 28 — sem driver — de Código 1 — não configurado), *Atualizações* (consulta sob demanda somente leitura via Windows Update Agent WUA), *Problemas* e *Histórico*.
8. **Sistema** — *Privacidade*, *Registro* (somente chaves allowlisted sob política `deny_write`) e *Diagnóstico* (eventos operacionais com exportação sanitizada sem PII).
9. **Recuperação** — Journal SQLite WAL com verificação de integridade SHA-256, snapshots e motor de reversão Compare-and-Swap.
10. **Configurações (rodapé)** — Troca imediata sem reiniciar entre **4 temas oficiais** (*Roxo (padrão)*, *Escuro*, *Claro*, *Alto contraste P&B*), suporte automático ao Alto Contraste do Windows, animações, som opt-in (desativado por padrão), retenção e verificação do `Ignite.AdminBroker.exe`.

## 3. Fluxo "Otimizar agora" (OP01 → OP02 → OP03)
1. **OP01 (Prévia):** Faz descoberta somente leitura (barra indeterminada, sem ETA fictício) e congela um plano com hash SHA-256 exibindo exatamente quais unidades seguras serão executadas e o que fica excluído (drivers, tuning, energia/estacionamento e apps R2).
2. **OP02 (Execução):** Executa unidade por unidade com progresso real (limitado a 99% até o estado terminal), cria snapshot pré-execução antes de qualquer manutenção local e permite cancelamento seguro.
3. **OP03 (Resultado):** Exibe comparativo real Antes/Depois (com `N/D` explícito para métricas não medidas, como temperatura sem driver de kernel ou FPS sem benchmark PresentMon).

## 4. Instalação e Desinstalação
- **Instalador Windows (`IGNITE_Setup_x64.exe`):** Requer Windows 10 Build 19044+ / Windows 11 x64. Por se tratar de compilação de desenvolvimento não assinada (`3.1.0-dev`), o Windows SmartScreen exibirá aviso de publicador desconhecido até que um certificado Authenticode EV/OV legítimo seja utilizado em distribuição pública.
- **Versão Portátil (`IGNITE_v3.1.0-dev_Portable_win-x64.zip`):** Extraia em qualquer pasta local e execute `IGNITE.exe` diretamente sem instalar o .NET SDK.
- **Desinstalação:** Ao desinstalar pelo Windows, o instalador pergunta explicitamente se deseja preservar suas preferências e o journal de recuperação em `%LOCALAPPDATA%\IGNITE`.
