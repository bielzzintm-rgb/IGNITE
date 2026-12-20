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
        new("performance", "Desempenho", "IconChart", false, ["F21", "F03", "F04", "F05", "F07", "F24"], "PERFORMANCE"),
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
        // 1. Início (F01)
        new("F01", "overview", "Início", "Visão geral",
            "Resumo em tempo real do seu PC com ações seguras • nada muda sem sua confirmação",
            "Otimizar agora", "Acompanhe uso de processador, placa de vídeo, memória e disco em tempo real.",
            ["inicio", "visao geral", "dashboard", "otimizar agora", "atalhos", "resumo", "status", "disco ativo"]),

        // 2. CPU (F02, CP01, CP02, F20)
        new("F02", "cpu", "CPU", "Visão geral CPU",
            "Velocidade atual, uso do processador, núcleos e aplicativos mais ativos",
            "Abrir Boost de fábrica", "Mostra o comportamento real do processador sem alterar configurações sozinho.",
            ["cpu", "processador", "topologia", "nucleos", "clock", "processos"]),

        new("CP01", "cpu", "CPU", "Estacionamento",
            "Veja quais núcleos do processador estão ativos ou em repouso para economizar energia",
            "Revisar desestacionamento", "Ajuste opcional na tomada com cópia de segurança para desfazer quando quiser.",
            ["estacionamento", "core parking", "parked", "cpu set", "desestacionar", "cpmincores", "numa"]),

        new("CP02", "cpu", "CPU", "Energia e suspensão",
            "Planos de energia do Windows, tempo de suspensão e perfil na tomada",
            "Revisar perfil de energia", "Mantém a bateria preservada e cria uma cópia segura antes de qualquer mudança.",
            ["energia", "suspensao", "power plan", "maximo desempenho", "equilibrado", "alto desempenho", "epp"]),

        new("F20", "cpu", "CPU", "Boost de fábrica",
            "Destrava o modo turbo original do processador via energia do Windows (sem overclock arriscado)",
            "Revisar perfil", "Usa apenas recursos oficiais do Windows, sem alterar voltagem ou limites de segurança.",
            ["boost", "tuning", "powrprof", "adaptativo", "maximo desempenho", "epp", "gpu", "adlx", "nvml"]),

        // 3. Desempenho (F21, F03, F04, F05, F07, F24)
        new("F21", "performance", "Desempenho", "Monitoramento",
            "Gráficos ao vivo de processador, placa de vídeo, memória e atividade do disco nos últimos 60 segundos",
            "Atualizar leitura", "Todas as leituras são reais; sensores não disponíveis no seu PC aparecem como N/D.",
            ["monitoramento", "sensores", "tempo real", "graficos", "temperatura", "sparkline", "60s", "snapshot"]),

        new("F03", "performance", "Desempenho", "Placa de vídeo",
            "Uso gráfico, memória de vídeo (VRAM), codificador de vídeo e temperatura oficial",
            "Consultar sensores", "Leitura segura sem instalar drivers extras no sistema.",
            ["gpu", "placa de video", "vram", "directx", "hardware", "driver", "encoder", "luid"]),

        new("F04", "performance", "Desempenho", "Memória",
            "Quanto de memória RAM está em uso, livre e em espera, sem fechar programas importantes",
            "Analisar memória", "Preserva a memória em espera útil do Windows para abrir aplicativos mais rápido.",
            ["ram", "memoria", "commit", "working set", "standby", "hard faults", "pagefile"]),

        new("F05", "performance", "Desempenho", "Processos",
            "Veja quais aplicativos estão usando mais processador e memória no momento",
            "Fechar app selecionado", "Processos essenciais do Windows e sistemas anti-cheat ficam sempre protegidos.",
            ["processos", "pid", "cpu processo", "ram processo", "fechar app"]),

        new("F24", "performance", "Desempenho", "Diagnóstico avançado",
            "Ferramentas extras de diagnóstico, prioridade para jogos e leitura local do OBS Studio",
            "Iniciar diagnóstico", "Uso opcional para investigar travamentos ou transmissões ao vivo.",
            ["diagnostico avancado", "metricas", "p95", "atraso", "etw", "wpr", "obs", "websocket", "ecoqos"]),

        // 4. Gaming (F32, F13, F22, WB01, F14, F15)
        new("F32", "gaming", "Gaming", "Jogos",
            "Seus jogos instalados (Steam, Epic ou manual) com preferências individuais por jogo",
            "Revisar perfil", "Modo seguro que não interfere com anti-cheat e só aplica quando você autorizar.",
            ["jogos", "biblioteca", "steam", "epic", "xbox", "perfil individual", "valorant", "cs2", "fortnite"]),

        new("F13", "gaming", "Gaming", "Perfis",
            "Perfis prontos para jogar, gravar vídeo ou fazer live (Discord, OBS, TikTok Live)",
            "Salvar perfil", "Protege o áudio e a transmissão durante jogos sem fechar programas sozinho.",
            ["gaming", "perfis", "jogo", "live", "tiktok", "obs", "discord", "conflito"]),

        new("F22", "gaming", "Gaming", "FPS e HUD",
            "Medidor de FPS ao vivo em tempo real com janelinha discreta por cima do jogo",
            "Mostrar / ocultar HUD", "Atalho rápido Ctrl+Shift+H • totalmente seguro para jogos com anti-cheat.",
            ["fps", "hud", "overlay", "frametime", "presentmon", "etw", "1% low", "p99", "click-through"]),

        new("WB01", "gaming", "Gaming", "Carga simultânea",
            "Equilibra recursos do PC quando você joga e faz live ou gravação ao mesmo tempo",
            "Aplicar ajuste seguro", "Identifica gargalos entre jogo, placa de vídeo e programa de live.",
            ["workload", "carga simultanea", "streaming", "live", "encoder", "frametime", "gargalo"]),

        new("F14", "gaming", "Gaming", "Latência e rede",
            "Teste de velocidade de resposta da sua internet (ping, variação e perda de pacotes)",
            "Abrir Rede e DNS", "Ajuda a identificar instabilidades na conexão antes de começar a jogar.",
            ["latencia", "rede", "ping", "jitter", "perda", "dns"]),

        new("F15", "gaming", "Gaming", "Benchmark",
            "Compare o desempenho antes e depois dos ajustes usando gravações reais de partidas",
            "Importar gravação de teste", "Calcula FPS médio, mínimo fluido e estabilidade para comparação real.",
            ["benchmark", "fps", "frametime", "1% low", "p99", "presentmon", "csv"]),

        // 5. Rede (F31, F31_DNS, F31_DIAG, F31_HIST)
        new("F31", "network", "Rede", "Visão geral",
            "Suas conexões de rede (cabo e Wi-Fi) e servidores DNS configurados atualmente",
            "Atualizar conexões", "Conexões corporativas ou VPN ficam protegidas contra alterações acidentais.",
            ["rede", "adaptadores", "ethernet", "wifi", "ip", "dns", "vpn", "nrpt"]),

        new("F31_DNS", "network", "Rede", "DNS",
            "Teste e compare servidores DNS (Cloudflare, Google, Quad9) para abrir sites mais rápido",
            "Testar servidores", "Você escolhe se quer aplicar, com opção de voltar ao DNS automático em 1 clique.",
            ["dns", "cloudflare", "google", "quad9", "resolver", "ipv4", "ipv6", "doh", "flush dns"]),

        new("F31_DIAG", "network", "Rede", "Diagnóstico",
            "Mede o tempo de resposta da internet, estabilidade do sinal e perda de pacotes",
            "Iniciar diagnóstico", "Somente leitura — não modifica configurações ocultas do Windows.",
            ["diagnostico de rede", "ping", "gateway", "jitter", "perda", "rota", "conectividade"]),

        new("F31_HIST", "network", "Rede", "Histórico",
            "Registro das mudanças de DNS com restauração rápida para a configuração anterior",
            "Restaurar DNS anterior", "Volta exatamente para o DNS automático ou anterior salvo antes da mudança.",
            ["historico dns", "restaurar dns", "dns automatico", "dhcp", "rollback rede"]),

        // 6. Debloat (F07, DB01, F06, F08, F11)
        new("F07", "debloat", "Debloat", "Debloat e limpeza",
            "Escolha serviços opcionais, programas de inicialização e arquivos temporários inúteis com pré-debloat em 1 clique",
            "Revisar e aplicar", "Antivírus, Windows Update, internet, som e anti-cheat ficam sempre protegidos.",
            ["debloat", "pre-debloat", "servicos opcionais", "recomendado", "checklist", "apps opcionais", "bloatware", "limpeza"]),

        new("DB01", "debloat", "Debloat", "Recursos e tarefas",
            "Lista de recursos opcionais do Windows e tarefas agendadas instaladas por aplicativos",
            "Revisar lista", "Tarefas essenciais de segurança e manutenção do Windows ficam sempre protegidas.",
            ["recursos", "tarefas agendadas", "task scheduler", "dism", "optional features"]),

        new("F06", "debloat", "Debloat", "Inicialização",
            "Programas que abrem automaticamente quando você liga o computador",
            "Desativar / reativar item", "Desative programas desnecessários e reative quando quiser com 1 clique.",
            ["inicializacao", "startup", "boot", "run"]),

        new("F08", "debloat", "Debloat", "Serviços",
            "Lista completa de serviços em segundo plano no Windows com explicação simples",
            "Inspecionar serviços", "Serviços essenciais ou em uso permanecem protegidos para manter o PC estável.",
            ["servicos", "services", "scm", "dependencias"]),

        new("F11", "debloat", "Debloat", "Armazenamento",
            "Encontra arquivos temporários inúteis que podem ser apagados com segurança para liberar espaço",
            "Limpar temporários", "Seus arquivos pessoais, fotos, documentos e jogos nunca são tocados.",
            ["armazenamento", "disco", "temporarios", "limpeza", "storage"]),

        // 7. Aplicativos (F12)
        new("F12", "apps", "Aplicativos", "Aplicativos",
            "Lista de programas instalados com remoção limpa pelo desinstalador oficial do Windows",
            "Desinstalar selecionado", "Componentes essenciais do sistema ficam protegidos para evitar erros.",
            ["aplicativos", "apps", "desinstalar", "edge", "webview2", "winget", "appx", "msi"]),

        // 8. Drivers (F19, DR06, DR02, DR03, DR04, DR05)
        new("F19", "drivers", "Drivers", "Central de drivers",
            "Veja todos os componentes do seu PC e os drivers instalados atualmente",
            "Verificar drivers", "Funciona de forma independente sem depender do Windows Update.",
            ["drivers", "pnp", "setupapi", "dispositivos", "hardware id"]),

        new("DR06", "drivers", "Drivers", "Servidor de drivers",
            "Catálogo independente assinado do IGNITE, importação oficial do fabricante e consulta opcional",
            "Importar pacote oficial", "Verifica assinatura digital e compatibilidade exata antes de qualquer instalação.",
            ["fontes drivers", "servidor drivers", "catalogo ignite", "importar inf", "cat", "pnp", "wua opcional", "driver feed"]),

        new("DR02", "drivers", "Drivers", "Ausentes",
            "Componentes do computador que ainda estão sem driver instalado ou sem configuração",
            "Revisar item", "Identifica dispositivos sem driver (código 28) mesmo sem internet.",
            ["drivers ausentes", "cm_prob 28", "codigo 28", "nao configurado"]),

        new("DR03", "drivers", "Drivers", "Atualizações",
            "Atualizações de driver compatíveis e verificadas disponíveis para o seu hardware",
            "Revisar atualização", "Instala um driver por vez, com cópia de segurança e sem reiniciar sozinho.",
            ["atualizacoes drivers", "ofertas", "pnp", "wua", "eula", "revisao pacote"]),

        new("DR04", "drivers", "Drivers", "Problemas",
            "Dispositivos com aviso de erro e opção segura para voltar ao driver anterior",
            "Revisar restauração", "Usa o mecanismo oficial do Windows sem apagar arquivos do sistema.",
            ["problemas drivers", "erro pnp", "rollback driver", "dirollbackdriver", "falha dispositivo"]),

        new("DR05", "drivers", "Drivers", "Histórico",
            "Registro de verificações, instalações e restaurações de drivers realizadas",
            "Atualizar histórico", "Guarda a versão anterior de cada driver alterado para consulta rápida.",
            ["historico drivers", "log drivers", "backup driver"]),

        // 9. Sistema (F09, F10, F16)
        new("F09", "system", "Sistema", "Privacidade",
            "Opções de privacidade do Windows e diagnóstico de hibernação sem reduzir sua segurança",
            "Revisar privacidade", "Antivírus, Firewall e atualizações do Windows continuam sempre ativos.",
            ["privacidade", "telemetria", "permissoes", "sistema"]),

        new("F10", "system", "Sistema", "Registro",
            "Visualização somente leitura de configurações internas importantes do Windows",
            "Visualizar chaves", "Apenas consulta — impede modificações perigosas no Registro do Windows.",
            ["registro", "registry", "inspetor", "chaves"]),

        new("F16", "system", "Sistema", "Compatibilidade",
            "Informações do seu Windows, hibernação, agrupamento de serviços e relatório de suporte",
            "Exportar diagnóstico", "O relatório oculta automaticamente seu nome de usuário e dados privados.",
            ["compatibilidade", "diagnostico", "build", "edicao", "sistema"]),

        // 10. Saúde do PC (F26, F27, F28, F29_CLEAN, F29) + Auxiliares
        new("F26", "health", "Saúde do PC", "Visão geral",
            "Resumo da proteção antivírus, integridade do Windows e saúde do seu SSD ou HD",
            "Analisar saúde", "Mostra o estado real de proteção sem desativar seu antivírus atual.",
            ["saude do pc", "antivirus", "seguranca", "diagnostico saude", "visao geral saude"]),

        new("F27", "health", "Saúde do PC", "Verificação de ameaças",
            "Verificação sob demanda com motor independente (ClamAV) e quarentena segura",
            "Iniciar verificação", "Apenas verifica arquivos; nada é movido ou apagado sem sua autorização.",
            ["clamav", "defender", "verificacao", "antivirus", "scan", "quarentena", "cofre", "ameacas"]),

        new("F28", "health", "Saúde do PC", "Reparação do Windows",
            "Verifica e corrige arquivos corrompidos do Windows usando as ferramentas oficiais do sistema",
            "Verificar integridade", "Faz primeiro o diagnóstico e só inicia reparo se você confirmar.",
            ["sfc", "dism", "reparacao windows", "cbs", "integridade", "restorehealth"]),

        new("F29_CLEAN", "health", "Saúde do PC", "Limpeza seletiva",
            "Libera espaço removendo arquivos temporários antigos com total proteção aos seus arquivos",
            "Analisar limpeza", "Nunca apaga Downloads, Documentos, fotos, saves de jogos ou senhas.",
            ["limpeza seletiva", "winsxs", "component store", "temporarios"]),

        new("F29", "health", "Saúde do PC", "SSD e disco",
            "Verifica temperatura, desgaste e saúde física dos seus SSDs e discos locais",
            "Verificar discos", "Avisa antecipadamente caso algum disco apresente sinais de desgaste ou erro.",
            ["ssd", "hdd", "smart", "chkdsk", "ntfs", "disco", "saude disco"]),

        new("F27_VAULT", "health", "Saúde do PC", "Cofre de quarentena",
            "Arquivos suspeitos isolados com segurança para não serem executados por acidente",
            "Atualizar cofre", "Mantido protegido mesmo se você atualizar ou reinstalar o IGNITE.",
            ["cofre", "quarentena", "vault", "descartar", "aes-gcm"]),

        new("F30", "health", "Saúde do PC", "Fila e pós-infecção",
            "Histórico de tarefas pesadas e conferência rápida após remoção de ameaças",
            "Verificar sistema", "Ajuda a conferir se algo suspeito ficou na inicialização ou nas configurações de rede.",
            ["fila manutencao", "pos infeccao", "hosts", "proxy", "servicos suspeitos", "jobs"]),

        // 11. Recuperação (F17)
        new("F17", "recovery", "Recuperação", "Recuperação",
            "Histórico de tudo o que foi alterado pelo IGNITE, com cópia de segurança e restauração em 1 clique",
            "Criar cópia de segurança", "Desfaz apenas o que o IGNITE alterou, respeitando ajustes feitos fora do aplicativo.",
            ["recuperacao", "rollback", "backup", "action ledger", "restaurar", "historico"]),

        // Footer: Configurações (F18, F23, F25)
        new("F18", "settings", "Configurações", "Aparência",
            "Escolha o visual do aplicativo (Roxo, Escuro, Claro ou Alto Contraste), animações e sons",
            "Salvar preferências", "As cores mudam na hora sem precisar reiniciar o aplicativo.",
            ["aparencia", "temas", "roxo", "escuro", "claro", "alto contraste", "lucide", "acessibilidade"]),

        new("F23", "settings", "Configurações", "Segundo plano",
            "Controle se o IGNITE fica minimizado perto do relógio e se inicia junto com o Windows",
            "Salvar preferências", "Você pode pausar o monitoramento ou encerrar o aplicativo a qualquer momento.",
            ["segundo plano", "bandeja", "tray", "inicializar com windows", "agente"]),

        new("F25", "settings", "Configurações", "Atualizações",
            "Verifique, baixe e instale novas versões do IGNITE automaticamente com verificação de segurança",
            "Verificar atualização", "Cria cópia de segurança automática antes de iniciar qualquer atualização.",
            ["atualizacoes", "update", "versao", "manifesto", "assinatura"]),

        // Fluxo guiado auxiliar
        new("OP01", "overview", "Início", "Otimização — prévia",
            "Veja exatamente o que será ajustado antes de confirmar",
            "Confirmar e aplicar", "Nenhuma alteração acontece antes de você confirmar.",
            ["previa", "otimizacao", "plano"]),

        new("OP02", "overview", "Início", "Otimização — em andamento",
            "Aplicando ajustes seguros passo a passo e conferindo cada resultado",
            "Acompanhar progresso", "Você pode acompanhar cada etapa em tempo real.",
            ["execucao", "progresso"]),

        new("OP03", "overview", "Início", "Otimização — resultado",
            "Resumo claro do que foi ajustado, o que permaneceu igual e como restaurar",
            "Voltar ao Início", "Mostra apenas resultados reais verificados no seu computador.",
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
