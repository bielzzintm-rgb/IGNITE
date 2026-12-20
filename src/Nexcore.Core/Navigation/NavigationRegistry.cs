namespace Nexcore.Core.Navigation;

public sealed record PrimaryNavArea(
    string Id,
    string Title,
    string IconKey,
    bool IsFooter,
    IReadOnlyList<string> ScreenIds,
    string SidebarRegion = "VISÃO GERAL");

public sealed record ScreenDescriptor(
    string Id,
    string AreaId,
    string AreaTitle,
    string Title,
    string Subtitle,
    string PrimaryActionLabel,
    string NextStepHint,
    IReadOnlyList<string> SearchKeywords);

/// <summary>
/// Normative IGNITE 5.5 navigation registry: 11 primary areas grouped into 3 sidebar regions
/// (VISÃO GERAL, PERFORMANCE, MANUTENÇÃO) + Configurações footer, 32 modules (F01-F32) + auxiliary views.
/// Strictly matches catalog/navigation.json, catalog/ui_icons.json (Lucide local) and docs/14_DESIGN_DESCRICOES.md.
/// Retired external handoff routes (tuning.official.handoff / Ryzen Master / drivers.open.official) are permanently removed (AC177, AC210).
/// </summary>
public static class NavigationRegistry
{
    public static readonly IReadOnlyList<PrimaryNavArea> PrimaryAreas =
    [
        new("overview", "Início", "IconHome", false, ["F01"], "VISÃO GERAL"),
        new("cpu", "CPU", "IconCpu", false, ["F02", "CP01", "CP02", "F20"], "PERFORMANCE"),
        new("performance", "Desempenho", "IconChart", false, ["F21", "F03", "F04", "F05", "F24"], "PERFORMANCE"),
        new("gaming", "Gaming", "IconGamepad", false, ["F32", "F13", "F22", "WB01", "F14", "F15"], "PERFORMANCE"),
        new("network", "Rede", "IconNetwork", false, ["F31", "F31_DNS", "F31_DIAG", "F31_HIST"], "PERFORMANCE"),
        new("debloat", "Debloat", "IconChecklist", false, ["F07", "DB01", "F06", "F08", "F11"], "MANUTENÇÃO"),
        new("apps", "Aplicativos", "IconApps", false, ["F12"], "MANUTENÇÃO"),
        new("drivers", "Drivers", "IconDriver", false, ["F19", "DR06", "DR02", "DR03", "DR04", "DR05"], "MANUTENÇÃO"),
        new("system", "Sistema", "IconSliders", false, ["F09", "F10", "F16"], "MANUTENÇÃO"),
        new("health", "Saúde do PC", "IconShieldCheck", false, ["F26", "F27", "F28", "F29_CLEAN", "F29"], "MANUTENÇÃO"),
        new("recovery", "Recuperação", "IconRestore", false, ["F17"], "MANUTENÇÃO")
    ];

    public static readonly PrimaryNavArea FooterArea =
        new("settings", "Configurações", "IconGear", true, ["F18", "F23", "F25"], "CONFIGURAÇÕES");

    public static readonly IReadOnlyList<ScreenDescriptor> Screens =
    [
        // 1. Início (F01) — NO core parking map/controls, NO energy/tuning controls (dashboard_excludes)
        new("F01", "overview", "Início", "Visão geral",
            "Monitoramento sincronizado (snapshot único) e ações independentes verificadas • sem alteração automática",
            "Otimizar agora", "Separa Disco ativo físico (%) de Armazenamento C: ocupado (%). Drivers, boost, segurança e DNS ficam fora do ciclo expresso.",
            ["inicio", "visao geral", "dashboard", "otimizar agora", "atalhos", "resumo", "status", "disco ativo"]),

        // 2. CPU (F02, CP01, CP02, F20)
        new("F02", "cpu", "CPU", "Visão geral CPU",
            "Frequência observada, uso PDH, topologia e processos por janela monotônica",
            "Abrir Boost e tuning", "Snapshot sincronizado por PID + StartTime UTC; frequência observada não garante clock fixo.",
            ["cpu", "processador", "topologia", "nucleos", "clock", "processos"]),

        new("CP01", "cpu", "CPU", "Estacionamento",
            "Exclusivo para CPU • mapa real via GetSystemCpuSetInformation (Parked) e ajuste verificado",
            "Aplicar desestacionamento (CA)", "Compõe no plano gerenciado único (PowrProf) sem desestacionamento oculto; readback e Compare-and-Swap.",
            ["estacionamento", "core parking", "parked", "cpu set", "desestacionar", "cpmincores", "numa"]),

        new("CP02", "cpu", "CPU", "Energia",
            "Planos de energia • Equilibrado, Alto desempenho e Máximo desempenho (CA) com readback real",
            "Aplicar Máximo desempenho (CA)", "Clona plano suportado (PROCTHROTTLEMIN/MAX=100, PERFEPP=0), preserva boost de fábrica e bateria (DC) intacta.",
            ["energia", "power plan", "maximo desempenho", "equilibrado", "alto desempenho", "epp"]),

        new("F20", "cpu", "CPU", "Boost e tuning",
            "Boost nativo por política de energia (PowrProf) sem aplicativos externos; sem OC físico de CPU",
            "Revisar preset", "Boost por política de energia; não altera multiplicador, tensão ou firmware. GPU R2 permanece bloqueada sem homologação física.",
            ["boost", "tuning", "powrprof", "adaptativo", "maximo desempenho", "epp", "gpu", "adlx", "nvml"]),

        // 3. Desempenho (F21, F03, F04, F05, F24)
        new("F21", "performance", "Desempenho", "Monitoramento",
            "Telemetria contínua sincronizada em 60s (CPU, GPU, VRAM, RAM, Disco ativo físico e sensores oficiais)",
            "Atualizar leitura", "Amostra única com sequência monotônica, fonte e idade; sensores ausentes exibem N/D.",
            ["monitoramento", "sensores", "tempo real", "graficos", "temperatura", "sparkline", "60s", "snapshot"]),

        new("F03", "performance", "Desempenho", "GPU e hardware",
            "Adaptadores gráficos por LUID, máximo de engine (3D/Encode/Copy), VRAM dedicada e sensores user-mode",
            "Consultar sensores", "Nunca soma porcentagens entre engines; temperatura AMD Overdrive 8 / NVML sem driver de kernel.",
            ["gpu", "placa de video", "vram", "directx", "hardware", "driver", "encoder", "luid"]),

        new("F04", "performance", "Desempenho", "Memória",
            "Pressão real de memória (GlobalMemoryStatusEx), commit separado, standby preservado e hard faults",
            "Analisar pressão", "Cache standby reutilizável não é purgado automaticamente; pagefile permanece intacto.",
            ["ram", "memoria", "commit", "working set", "standby", "hard faults", "pagefile"]),

        new("F05", "performance", "Desempenho", "Processos",
            "Consumo por intervalo com identidade PID + StartTime UTC, prioridade segura e fechamento gracioso",
            "Fechar app selecionado", "Processos protegidos e PIDs reutilizados são rejeitados automaticamente (AC06).",
            ["processos", "pid", "cpu processo", "ram processo", "fechar app"]),

        new("F24", "performance", "Desempenho", "Diagnóstico avançado",
            "Diagnóstico de métricas (p95 idade/render, atraso, drops), WPR/ETW limitado, Workload Balance e OBS local",
            "Iniciar diagnóstico", "Compara medições na mesma janela e fonte; regras Workload Balance nunca tocam em anti-cheat.",
            ["diagnostico avancado", "metricas", "p95", "atraso", "etw", "wpr", "obs", "websocket", "ecoqos"]),

        // 4. Gaming (F32, F13, F22, WB01, F14, F15)
        new("F32", "gaming", "Gaming", "Jogos",
            "Biblioteca local (Steam, Epic, Xbox/UWP e executável manual verificado) com perfis individuais por instalação",
            "Revisar perfil", "Regra salva não significa regra aplicada; ativação automática desligada por padrão; sem injeção ou IFEO.",
            ["jogos", "biblioteca", "steam", "epic", "xbox", "perfil individual", "valorant", "cs2", "fortnite"]),

        new("F13", "gaming", "Gaming", "Perfis",
            "Perfis locais opt-in (Competitivo, Gravação local, Browser, Discord, TikTok Live, OBS, Personalizado)",
            "Salvar perfil", "Detecção passiva sem injeção; preserva encoder/áudio/voz em Jogo + LIVE.",
            ["gaming", "perfis", "jogo", "live", "tiktok", "obs", "discord", "conflito"]),

        new("F22", "gaming", "Gaming", "FPS e HUD",
            "ETW nativo DXGI/D3D9 / PresentMon externo sem injeção (FPS apresentado vs exibido, 1% Low, P99) e HUD externo",
            "Mostrar / ocultar HUD", "HUD externo click-through (Ctrl+Shift+H); amostras < 1000 quadros exibem rótulo preliminar.",
            ["fps", "hud", "overlay", "frametime", "presentmon", "etw", "1% low", "p99", "click-through"]),

        new("WB01", "gaming", "Gaming", "Carga simultânea",
            "Diagnóstico e balanceamento reversível para jogar e transmitir (CPU, GPU 3D, Encoder, VRAM, RAM)",
            "Aplicar regra reversível", "Não encerra TikTok/OBS nem interfere em anti-cheat; ausência de dados = N/D.",
            ["workload", "carga simultanea", "streaming", "live", "encoder", "frametime", "gargalo"]),

        new("F14", "gaming", "Gaming", "Latência e rede",
            "Diagnóstico explícito de ping, jitter e perda com atalho direto para a área Rede / IGNITE DNS (F31)",
            "Abrir Rede e DNS", "Latência ICMP de rede não equivale a frametime ou input lag físico.",
            ["latencia", "rede", "ping", "jitter", "perda", "dns"]),

        new("F15", "gaming", "Gaming", "Benchmark",
            "Comparativo pareado A/B/C/D com estatísticas determinísticas (FPS, 1% Low, p99) e exportação CSV",
            "Importar CSV PresentMon", "Resultados reais dependem de hardware, cena e mínimo de 5 pares.",
            ["benchmark", "fps", "frametime", "1% low", "p99", "presentmon", "csv"]),

        // 5. Rede (F31, F31_DNS, F31_DIAG, F31_HIST) — NEW 5.1.1 / 5.5 AREA
        new("F31", "network", "Rede", "Visão geral",
            "Adaptadores locais, estado, GUID/LUID, família IPv4/IPv6, políticas VPN/MDM/NRPT e DNS efetivo",
            "Atualizar adaptadores", "Mutação de DNS bloqueada automaticamente em VPN, MDM, domínio corporativo, NRPT ou jogo/live ativo.",
            ["rede", "adaptadores", "ethernet", "wifi", "ip", "dns", "vpn", "nrpt"]),

        new("F31_DNS", "network", "Rede", "DNS",
            "IGNITE DNS nativo por interface (IPv4/IPv6 separados), benchmark direto de resolvers e reversão CAS",
            "Testar servidores", "DNS mais rápido não garante redução de ping em jogo nem ganho de FPS; nunca mistura resolvers de perfis diferentes.",
            ["dns", "cloudflare", "google", "quad9", "resolver", "ipv4", "ipv6", "doh", "flush dns"]),

        new("F31_DIAG", "network", "Rede", "Diagnóstico",
            "Diagnóstico separado de consulta DNS, ping ICMP ao gateway, jitter (delta consecutivo) e perda de pacotes",
            "Iniciar diagnóstico", "ICMP bloqueado exibe N/D; não altera MTU, QoS, Winsock ou registro TCP.",
            ["diagnostico de rede", "ping", "gateway", "jitter", "perda", "rota", "conectividade"]),

        new("F31_HIST", "network", "Rede", "Histórico",
            "Snapshots persistidos de alterações de DNS (DHCP vs estático por família) com restauração Compare-and-Swap",
            "Restaurar DNS anterior", "Restaura exatamente o modo anterior (automático/DHCP ou lista estática) se o estado atual coincidir.",
            ["historico dns", "restaurar dns", "dns automatico", "dhcp", "rollback rede"]),

        // 6. Debloat (F07, DB01, F06, F08, F11)
        new("F07", "debloat", "Debloat", "Debloat",
            "Preset conservador 'Recomendado — serviços opcionais do Windows' + checklist granular editável com reversão CAS",
            "Revisar e aplicar", "Nenhum item é aplicado automaticamente; serviços críticos, Update, Defender, rede e anti-cheat permanecem bloqueados.",
            ["debloat", "servicos opcionais", "recomendado", "checklist", "apps opcionais", "bloatware"]),

        new("DB01", "debloat", "Debloat", "Recursos e tarefas",
            "Inventário de recursos opcionais do Windows e tarefas agendadas de terceiros",
            "Revisar dependências", "Windows Defender, servicing e tarefas críticas do sistema permanecem protegidos.",
            ["recursos", "tarefas agendadas", "task scheduler", "dism", "optional features"]),

        new("F06", "debloat", "Debloat", "Inicialização",
            "Inventário HKCU/HKLM/Pastas com desativação e reversão HKCU verificadas via readback",
            "Desativar / restaurar item HKCU", "Itens de segurança do sistema são bloqueados permanentemente (AC07).",
            ["inicializacao", "startup", "boot", "run"]),

        new("F08", "debloat", "Debloat", "Serviços",
            "Estado, início, árvore de dependências (SCM) e proteção de serviços críticos do Windows",
            "Inspecionar dependências", "Serviços críticos ou com dependentes ativos permanecem protegidos.",
            ["servicos", "services", "scm", "dependencias"]),

        new("F11", "debloat", "Debloat", "Armazenamento",
            "Prévia e limpeza R2 confirmada de temporários com proteção anti-reparse e anti-TOCTOU",
            "Limpar temporários confirmados", "Dados pessoais nunca são tocados; exclusão R2 exige confirmação explícita.",
            ["armazenamento", "disco", "temporarios", "limpeza", "storage"]),

        // 7. Aplicativos (F12)
        new("F12", "apps", "Aplicativos", "Aplicativos",
            "Inventário Win32/MSI e AppX com desinstalação oficial verificada e proteção Edge/WebView2",
            "Desinstalar via método oficial", "Edge somente se remoção oficial suportada; WebView2 sempre protegido (AC69).",
            ["aplicativos", "apps", "desinstalar", "edge", "webview2", "winget", "appx", "msi"]),

        // 8. Drivers (F19, DR06, DR02, DR03, DR04, DR05)
        new("F19", "drivers", "Drivers", "Central de drivers",
            "Inventário PnP offline (SetupAPI/CfgMgr32) independente do Windows Update",
            "Verificar drivers", "Funciona 100% offline mesmo sem WUA; sem oferta não significa 'todos atualizados'.",
            ["drivers", "pnp", "setupapi", "dispositivos", "hardware id"]),

        new("DR06", "drivers", "Drivers", "Fontes",
            "Três caminhos independentes: Catálogo IGNITE assinado, Importação local INF/CAT e Windows Update opcional",
            "Importar pacote local (INF/CAT)", "Nunca reabilita WUA nem usa bancos não auditados; importação valida confiança OS, hash e dispositivos afetados.",
            ["fontes drivers", "catalogo ignite", "importar inf", "cat", "pnp", "wua opcional", "driver feed"]),

        new("DR02", "drivers", "Drivers", "Ausentes",
            "Dispositivos sem driver (CM_PROB 28) e não configurados (CM_PROB 1) com revisão individual",
            "Revisar item", "Diagnóstico offline completo; instalação exige verificação de assinatura, rank e backup.",
            ["drivers ausentes", "cm_prob 28", "codigo 28", "nao configurado"]),

        new("DR03", "drivers", "Drivers", "Atualizações",
            "Ofertas verificadas por fonte (Catálogo assinado, pacote local validado ou WUA opcional)",
            "Revisar e instalar oferta", "Um pacote INF/oferta R2 por vez, sem /force, sem /reboot automático, com readback por instância.",
            ["atualizacoes drivers", "ofertas", "pnp", "wua", "eula", "revisao pacote"]),

        new("DR04", "drivers", "Drivers", "Problemas",
            "Dispositivos com falha PnP ativa e rollback nativo (DiRollbackDriver) quando backup verificado",
            "Revisar rollback nativo", "Nunca exclui Driver Store nem usa DDU/desinstalação forçada.",
            ["problemas drivers", "erro pnp", "rollback driver", "dirollbackdriver", "falha dispositivo"]),

        new("DR05", "drivers", "Drivers", "Histórico",
            "Registro auditável de verificações, importações, instalações e rollbacks de drivers",
            "Atualizar histórico", "Preserva versão anterior, INF publicado, provedor e status de reinício.",
            ["historico drivers", "log drivers", "backup driver"]),

        // 9. Sistema (F09, F10, F16)
        new("F09", "system", "Sistema", "Privacidade",
            "Preferências suportadas do Windows com impacto explícito e sem comprometer segurança",
            "Revisar privacidade", "Windows Update, Defender, Firewall e logs de auditoria permanecem protegidos.",
            ["privacidade", "telemetria", "permissoes", "sistema"]),

        new("F10", "system", "Sistema", "Registro",
            "Inspetor somente leitura de chaves allowlisted (política deny_write)",
            "Inspecionar chaves", "Escrita livre no registro é bloqueada por segurança.",
            ["registro", "registry", "inspetor", "chaves"]),

        new("F16", "system", "Sistema", "Compatibilidade",
            "Diagnóstico do ambiente Windows, edição, arquitetura, build, privilégios e políticas",
            "Exportar diagnóstico", "Relatório redigido sem dados pessoais ou chaves sensíveis.",
            ["compatibilidade", "diagnostico", "build", "edicao", "sistema"]),

        // 10. Saúde do PC (F26, F27, F28, F29_CLEAN, F29) + Auxiliares F27_VAULT / F30
        new("F26", "health", "Saúde do PC", "Visão geral",
            "Inventário de segurança WSC/Defender/ClamAV, integridade Windows, SSD e fila global de manutenção",
            "Atualizar diagnóstico", "Exibe fonte, data e N/D explícito; nunca substitui ou desativa antivírus residente.",
            ["saude do pc", "antivirus", "seguranca", "diagnostico saude", "visao geral saude"]),

        new("F27", "health", "Saúde do PC", "Verificação de ameaças",
            "ClamAV independente sob demanda + Windows Defender opcional + Cofre de Quarentena AES-256-GCM/DPAPI",
            "Executar verificação prioritária", "Scan read-only; quarentena R2 exige confirmação individual e nunca restaura ameaças.",
            ["clamav", "defender", "verificacao", "antivirus", "scan", "quarentena", "cofre", "ameacas"]),

        new("F28", "health", "Saúde do PC", "Reparação do Windows",
            "Diagnóstico separado de reparo: DISM CheckHealth/ScanHealth, RestoreHealth e SFC /verifyonly ou /scannow",
            "Diagnosticar integridade", "Ordem obrigatória DISM antes de SFC com correlação CBS.log; nunca encerra TiWorker/TrustedInstaller.",
            ["sfc", "dism", "reparacao windows", "cbs", "integridade", "restorehealth"]),

        new("F29_CLEAN", "health", "Saúde do PC", "Limpeza seletiva",
            "Limpeza segura reutilizando F11 + análise de WinSxS sem /ResetBase",
            "Analisar limpeza", "Protege Downloads, Documentos, saves, perfis de navegador, Recovery, pagefile e Defender.",
            ["limpeza seletiva", "winsxs", "component store", "temporarios"]),

        new("F29", "health", "Saúde do PC", "SSD e disco",
            "Sensores físicos WMI (temperatura, desgaste, horas, erros) e CHKDSK NTFS sob consentimento separado",
            "Verificar discos físicos", "HDD exibe desgaste N/D; alerta de falha recomenda backup imediato.",
            ["ssd", "hdd", "smart", "chkdsk", "ntfs", "disco", "saude disco"]),

        new("F27_VAULT", "health", "Saúde do PC", "Cofre de quarentena",
            "Itens isolados exclusivamente pelo ClamAV com cifragem AES-256-GCM/DPAPI e descarte irreversível R2",
            "Atualizar cofre", "Sem restauração de ameaça; preservado automaticamente na desinstalação (AC144).",
            ["cofre", "quarentena", "vault", "descartar", "aes-gcm"]),

        new("F30", "health", "Saúde do PC", "Fila e pós-infecção",
            "Lock global de manutenção pesada, reconciliação de jobs e inventário pós-infecção (hosts, serviços, proxy, tarefas)",
            "Inspecionar pós-infecção", "Infecção ativa bloqueia tuning/reparo imprudente e recomenda recuperação confiável.",
            ["fila manutencao", "pos infeccao", "hosts", "proxy", "servicos suspeitos", "jobs"]),

        // 11. Recuperação (F17)
        new("F17", "recovery", "Recuperação", "Recuperação",
            "Action Ledger SHA-256, snapshots SQLite Online Backup, reversão Compare-and-Swap e histórico completo",
            "Criar backup SQLite", "Reversão nunca sobrescreve mudanças feitas externamente pelo usuário ou pelo Windows.",
            ["recuperacao", "rollback", "backup", "action ledger", "restaurar", "historico"]),

        // Footer: Configurações (F18, F23, F25)
        new("F18", "settings", "Configurações", "Aparência",
            "Quatro temas (Roxo IGNITE, Escuro, Claro, Alto Contraste), ícones Lucide locais, movimento reduzido e sons opt-in",
            "Salvar preferências", "Respeita Alto Contraste e preferências de animação do Windows.",
            ["aparencia", "temas", "roxo", "escuro", "claro", "alto contraste", "lucide", "acessibilidade"]),

        new("F23", "settings", "Configurações", "Segundo plano",
            "Agente de sessão único na bandeja Win32, inicialização opt-in (HKCU\\Run) e reaplicação segura R1",
            "Salvar segundo plano", "Nunca reaplica ações R2, drivers, tuning, segurança ou DNS no boot.",
            ["segundo plano", "bandeja", "tray", "inicializar com windows", "agente"]),

        new("F25", "settings", "Configurações", "Atualizações",
            "Atualização in-app via manifesto HTTPS assinado (RSA-PSS/ECDSA), anti-downgrade, WinVerifyTrust e backup pré-update",
            "Verificar atualização", "Canal separado do feed de drivers e DB do ClamAV; exibe 'Canal não configurado' sem URL pública oficial.",
            ["atualizacoes", "update", "versao", "manifesto", "assinatura"]),

        // Fluxo guiado auxiliar (OP01-OP03)
        new("OP01", "overview", "Início", "Otimização — prévia",
            "Plano congelado com hash SHA-256 e TTL 15 min antes de qualquer alteração segura",
            "Confirmar e executar", "Nenhuma mudança ocorre antes da confirmação explícita.",
            ["previa", "otimizacao", "plano"]),

        new("OP02", "overview", "Início", "Otimização — execução",
            "Execução controlada com progresso real por unidade concluída e verificada",
            "Acompanhar execução", "Nunca excede 99% antes do readback final.",
            ["execucao", "progresso"]),

        new("OP03", "overview", "Início", "Otimização — resultado",
            "Relatório auditável com itens alterados, ignorados, verificados e opções de reversão",
            "Voltar ao Início", "Distingue claramente dados reais, estimados e não medidos.",
            ["resultado", "relatorio"])
    ];

    public static ScreenDescriptor GetScreen(string screenId) =>
        Screens.FirstOrDefault(s => string.Equals(s.Id, screenId, StringComparison.OrdinalIgnoreCase))
        ?? Screens[0];

    public static PrimaryNavArea GetArea(string areaId)
    {
        if (string.Equals(FooterArea.Id, areaId, StringComparison.OrdinalIgnoreCase))
            return FooterArea;
        return PrimaryAreas.FirstOrDefault(a => string.Equals(a.Id, areaId, StringComparison.OrdinalIgnoreCase))
            ?? PrimaryAreas[0];
    }

    public static IReadOnlyList<ScreenDescriptor> GetScreensForArea(string areaId)
    {
        var area = GetArea(areaId);
        return area.ScreenIds
            .Select(GetScreen)
            .ToArray();
    }

    public static IReadOnlyList<ScreenDescriptor> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Screens.Where(s => !s.Id.StartsWith("OP", StringComparison.Ordinal)).ToArray();

        string q = query.Trim();
        return Screens
            .Where(s => !s.Id.StartsWith("OP", StringComparison.Ordinal)
                && (s.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.AreaTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.SearchKeywords.Any(k => k.Contains(q, StringComparison.OrdinalIgnoreCase))))
            .ToArray();
    }
}
