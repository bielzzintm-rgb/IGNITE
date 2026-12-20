namespace Nexcore.Core.Compatibility;

public enum PlatformTier
{
    Win11HomeProX64,
    Win11EnterpriseX64,
    Win10LtscEnterpriseX64,
    Win11Arm64,
    Win10ConsumerUnsupported,
    WindowsServerUnsupported,
    X86Unsupported,
    WineUnsupported,
    UnknownUnsupported
}

public enum FeatureGateStatus
{
    Supported,
    ReadOnlyOnly,
    DegradedGraceful,
    BlockedByPolicy,
    Unsupported
}

public sealed record PlatformEnvironmentFacts(
    string OsCaption,
    string OsEdition,
    int OsBuild,
    string Architecture,
    bool IsServer,
    bool IsWine,
    bool IsVirtualMachine,
    bool IsWindowsSandbox,
    bool HasBattery,
    bool IsOnBattery,
    bool HvciEnabled,
    bool PolicyManaged,
    string CpuName,
    string CpuVendor,
    int PhysicalCores,
    int LogicalProcessors,
    int ProcessorGroupCount,
    double TotalRamGb,
    IReadOnlyList<string> GpuNames,
    IReadOnlyList<string> GpuVendors,
    bool HasDiscreteGpu,
    bool HasThermalSensor,
    bool HasNvmeOrSsd,
    int DpiScalePercent = 100,
    int MonitorCount = 1);

public sealed record FeatureCompatibilityEntry(
    string FeatureId,
    string ModuleName,
    FeatureGateStatus Status,
    string StatusLabelPtBr,
    bool CanMutate,
    string Reason);

public sealed record PlatformCompatibilityReport(
    PlatformTier Tier,
    string TierLabelPtBr,
    bool IsWriteAllowedOnPlatform,
    string PlatformSummary,
    IReadOnlyList<string> DegradationNotes,
    IReadOnlyList<FeatureCompatibilityEntry> Features)
{
    public int SupportedCount => Features.Count(f => f.Status == FeatureGateStatus.Supported);
    public int ReadOnlyOrDegradedCount => Features.Count(f => f.Status is FeatureGateStatus.ReadOnlyOnly or FeatureGateStatus.DegradedGraceful);
    public int BlockedOrUnsupportedCount => Features.Count(f => f.Status is FeatureGateStatus.BlockedByPolicy or FeatureGateStatus.Unsupported);
}

/// <summary>
/// Pure, deterministic, fail-closed OS &amp; hardware compatibility matrix evaluator
/// implementing docs/05_COMPATIBILITY.md (AC01, AC21, AC27, AC58–AC61).
/// Covers Win11 Home/Pro/Enterprise, Win10 LTSC, ARM64, Server, 32-bit, Wine,
/// Intel/AMD/NVIDIA/Virtual GPU, VM sensor absence, Battery/AC, HVCI, >64 logical cores, HDD/SSD, and DPI.
/// </summary>
public static class PlatformCompatibilityEngine
{
    public static PlatformTier ClassifyPlatformTier(PlatformEnvironmentFacts f)
    {
        if (f.IsWine) return PlatformTier.WineUnsupported;
        if (f.IsServer) return PlatformTier.WindowsServerUnsupported;

        string arch = (f.Architecture ?? "").Trim();
        if (arch.Equals("X86", StringComparison.OrdinalIgnoreCase))
            return PlatformTier.X86Unsupported;

        if (f.OsBuild <= 0 || string.IsNullOrWhiteSpace(f.OsEdition)
            || f.OsEdition.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return PlatformTier.UnknownUnsupported;
        }

        if (arch.Equals("Arm64", StringComparison.OrdinalIgnoreCase))
            return f.OsBuild >= 22000 ? PlatformTier.Win11Arm64 : PlatformTier.UnknownUnsupported;

        if (!arch.Equals("X64", StringComparison.OrdinalIgnoreCase))
            return PlatformTier.UnknownUnsupported;

        bool isEnterpriseOrLtsc =
            f.OsEdition.Contains("Enterprise", StringComparison.OrdinalIgnoreCase)
            || f.OsEdition.Contains("Education", StringComparison.OrdinalIgnoreCase)
            || f.OsCaption.Contains("LTSC", StringComparison.OrdinalIgnoreCase)
            || f.OsCaption.Contains("LTSB", StringComparison.OrdinalIgnoreCase);

        if (f.OsBuild >= 22000)
            return isEnterpriseOrLtsc ? PlatformTier.Win11EnterpriseX64 : PlatformTier.Win11HomeProX64;

        if (f.OsBuild >= 19044 && isEnterpriseOrLtsc)
            return PlatformTier.Win10LtscEnterpriseX64;

        if (f.OsBuild >= 19041)
            return PlatformTier.Win10ConsumerUnsupported;

        return PlatformTier.UnknownUnsupported;
    }

    public static PlatformCompatibilityReport Evaluate(PlatformEnvironmentFacts f)
    {
        ArgumentNullException.ThrowIfNull(f);

        var tier = ClassifyPlatformTier(f);
        bool writeAllowed = tier is PlatformTier.Win11HomeProX64
            or PlatformTier.Win11EnterpriseX64
            or PlatformTier.Win10LtscEnterpriseX64;

        string tierLabel = tier switch
        {
            PlatformTier.Win11HomeProX64 => "Windows 11 x64 Home/Pro (Prioridade P0)",
            PlatformTier.Win11EnterpriseX64 => "Windows 11 x64 Enterprise/Education (Prioridade P1)",
            PlatformTier.Win10LtscEnterpriseX64 => "Windows 10 LTSC/Enterprise x64 (Prioridade P1)",
            PlatformTier.Win11Arm64 => "Windows 11 ARM64 (Prioridade P1 — build ARM64 nativo exigido)",
            PlatformTier.Win10ConsumerUnsupported => "Windows 10 comum (Não anunciado — somente leitura)",
            PlatformTier.WindowsServerUnsupported => "Windows Server (Não suportado — escrita bloqueada)",
            PlatformTier.X86Unsupported => "Windows 32 bits / x86 (Não suportado — escrita bloqueada)",
            PlatformTier.WineUnsupported => "Ambiente Wine/compatibilidade (Não suportado — escrita bloqueada)",
            _ => "Plataforma desconhecida ou fora de suporte (Fail-closed — escrita bloqueada)"
        };

        var notes = new List<string>();
        if (!writeAllowed)
            notes.Add($"Escrita bloqueada automaticamente nesta plataforma ({tierLabel}).");
        if (f.IsWindowsSandbox)
            notes.Add("Windows Sandbox detectado (VM isolada descartável sem SDK): sensores físicos degradam para N/D com segurança.");
        else if (f.IsVirtualMachine)
            notes.Add("Máquina virtual detectada: sensores físicos ausentes exibem N/D sem falhas.");
        if (f.HvciEnabled)
            notes.Add("Integridade de Memória (HVCI) ativa e preservada — o IGNITE nunca a desativa.");
        if (f.PolicyManaged)
            notes.Add("Política corporativa/MDM detectada: áreas gerenciadas permanecem bloqueadas.");
        if (f.HasBattery && f.IsOnBattery)
            notes.Add("Operando na bateria (DC): perfis de energia CA, estacionamento CA e desativação de hibernação bloqueados.");
        if (!f.HasThermalSensor)
            notes.Add("Sensor térmico oficial indisponível: exibido como N/D (política driver-free preservada).");
        if (!f.HasNvmeOrSsd)
            notes.Add("Nenhum SSD/NVMe com contador de desgaste detectado: indicador de desgaste permanece N/D.");
        if (f.LogicalProcessors > 64 || f.ProcessorGroupCount > 1)
            notes.Add($"Sistema multi-grupo ({f.LogicalProcessors} processadores lógicos / {System.Math.Max(1, f.ProcessorGroupCount)} grupos): consulta segura por grupos.");
        if (f.GpuVendors.Count > 1)
            notes.Add($"Múltiplas GPUs detectadas ({string.Join(" + ", f.GpuVendors)}): telemetria separada por adaptador.");
        if (f.DpiScalePercent > 100)
            notes.Add($"Escalonamento DPI {f.DpiScalePercent}% ativo em {System.Math.Max(1, f.MonitorCount)} monitor(es).");

        var features = new List<FeatureCompatibilityEntry>
        {
            EvaluatePlatformGate(f, tier, writeAllowed),
            EvaluateHvciGate(f),
            EvaluateSensorsGate(f),
            EvaluateCpuTopologyGate(f),
            EvaluateCpuPowerGate(f, writeAllowed, "cpu.parking", "CPU • Estacionamento de núcleos"),
            EvaluateCpuPowerGate(f, writeAllowed, "cpu.boost", "CPU • Boost de fábrica (PowrProf)"),
            EvaluateGpuGate(f),
            EvaluateStorageSmartGate(f),
            EvaluateDebloatServicesGate(f, writeAllowed),
            EvaluateIndependentDriversGate(f, writeAllowed),
            EvaluateHibernateGate(f, writeAllowed),
            new("system.svchost", "Sistema • Agrupamento de serviços (svchost)",
                FeatureGateStatus.ReadOnlyOnly, "Somente leitura", false,
                "Diagnóstico somente leitura por política de segurança (AC235–AC236); escrita desabilitada em produção."),
            EvaluateGamingHudGate(f),
            EvaluateDpiViewportGate(f)
        };

        string summary = writeAllowed
            ? $"{tierLabel} • {f.OsCaption} (Build {f.OsBuild}, {f.Architecture}) • {f.CpuVendor}/{f.PhysicalCores}C-{f.LogicalProcessors}T • {f.TotalRamGb:F1} GB RAM"
            : $"{tierLabel} • {f.OsCaption} (Build {f.OsBuild}, {f.Architecture}) • Somente diagnóstico (sem mutação)";

        return new PlatformCompatibilityReport(tier, tierLabel, writeAllowed, summary, notes, features);
    }

    private static FeatureCompatibilityEntry EvaluatePlatformGate(PlatformEnvironmentFacts f, PlatformTier tier, bool writeAllowed)
    {
        if (writeAllowed)
            return new("platform.os", "Sistema Operacional e Arquitetura", FeatureGateStatus.Supported, "Suportado", true,
                $"{f.OsCaption} (Build {f.OsBuild}, {f.Architecture}, edição {f.OsEdition}).");
        if (tier == PlatformTier.Win11Arm64)
            return new("platform.os", "Sistema Operacional e Arquitetura", FeatureGateStatus.DegradedGraceful, "Parcial (ARM64)", false,
                "Windows 11 ARM64 requer build ARM64 nativo homologado; módulos x64 permanecem em somente leitura.");
        return new("platform.os", "Sistema Operacional e Arquitetura", FeatureGateStatus.Unsupported, "Não suportado", false,
            $"{f.OsCaption} (Build {f.OsBuild}, {f.Architecture}) fora do escopo suportado; alterações bloqueadas.");
    }

    private static FeatureCompatibilityEntry EvaluateHvciGate(PlatformEnvironmentFacts f) =>
        new("security.hvci", "Segurança • Integridade de Memória (HVCI)",
            FeatureGateStatus.Supported, f.HvciEnabled ? "HVCI ativo e preservado" : "Compatível (driver-free)", false,
            f.HvciEnabled
                ? "HVCI detectado ativo. O IGNITE opera 100% em user-mode (zero drivers de kernel) sem desativar proteções."
                : "Operação 100% em user-mode sem drivers de kernel; compatível com HVCI ativado a qualquer momento.");

    private static FeatureCompatibilityEntry EvaluateSensorsGate(PlatformEnvironmentFacts f)
    {
        if (f.IsVirtualMachine || !f.HasThermalSensor)
        {
            return new("telemetry.sensors", "Monitoramento • Sensores de Hardware",
                FeatureGateStatus.DegradedGraceful, "Degradado (N/D gracioso)", false,
                f.IsVirtualMachine
                    ? "VM/Sandbox sem sensores físicos: métricas indisponíveis aparecem como N/D sem erro ou crash."
                    : "Sensor térmico oficial ausente ou restrito: temperatura exibida como N/D mantendo CPU/RAM/Disco/Processos ativos.");
        }
        return new("telemetry.sensors", "Monitoramento • Sensores de Hardware",
            FeatureGateStatus.Supported, "Suportado", false,
            "Telemetria oficial user-mode ativa (CPU, GPU, RAM, Disco físico PDH e sensores suportados).");
    }

    private static FeatureCompatibilityEntry EvaluateCpuTopologyGate(PlatformEnvironmentFacts f)
    {
        bool multiGroup = f.LogicalProcessors > 64 || f.ProcessorGroupCount > 1;
        return new("cpu.topology", "CPU • Topologia e Núcleos",
            FeatureGateStatus.Supported, multiGroup ? "Suportado (Multi-grupo >64T)" : "Suportado", false,
            $"CPU {f.CpuVendor} ({f.PhysicalCores} físicos / {f.LogicalProcessors} lógicos, {System.Math.Max(1, f.ProcessorGroupCount)} grupo(s)).");
    }

    private static FeatureCompatibilityEntry EvaluateCpuPowerGate(PlatformEnvironmentFacts f, bool writeAllowed, string id, string name)
    {
        if (!writeAllowed)
            return new(id, name, FeatureGateStatus.Unsupported, "Bloqueado (SO)", false, "Escrita bloqueada nesta plataforma.");
        if (f.PolicyManaged)
            return new(id, name, FeatureGateStatus.BlockedByPolicy, "Bloqueado por Política", false, "Política corporativa/GPO de energia ativa; ajuste preservado somente leitura.");
        if (f.IsVirtualMachine)
            return new(id, name, FeatureGateStatus.ReadOnlyOnly, "Somente leitura (VM)", false, "Hypervisor virtualiza estados de energia da CPU; ajuste físico desabilitado em VM.");
        if (f.HasBattery && f.IsOnBattery)
            return new(id, name, FeatureGateStatus.BlockedByPolicy, "Bloqueado na bateria", false, "Conecte à tomada (CA) para revisar ajustes de energia ou estacionamento.");
        return new(id, name, FeatureGateStatus.Supported, "Suportado (Na tomada)", true,
            "Pronto para prévia e confirmação com clone seguro do plano e reversão CAS.");
    }

    private static FeatureCompatibilityEntry EvaluateGpuGate(PlatformEnvironmentFacts f)
    {
        if (f.GpuNames.Count == 0 || f.IsVirtualMachine || f.GpuNames.All(g => g.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) || g.Contains("Basic Render", StringComparison.OrdinalIgnoreCase)))
        {
            return new("gpu.telemetry", "GPU • Telemetria e Sensores",
                FeatureGateStatus.DegradedGraceful, "Virtual / Básica (N/D)", false,
                "GPU virtual ou Microsoft Basic Display detectada: sensores 3D/VRAM/temperatura degradam graciosamente para N/D.");
        }
        string vendors = f.GpuVendors.Count > 0 ? string.Join(" + ", f.GpuVendors) : "Genérico";
        return new("gpu.telemetry", "GPU • Telemetria e Sensores",
            FeatureGateStatus.Supported, $"Suportado ({vendors})", false,
            $"{f.GpuNames.Count} adaptador(es) detectado(s) ({string.Join(", ", f.GpuNames.Take(2))}); leitura oficial user-mode sem driver de kernel.");
    }

    private static FeatureCompatibilityEntry EvaluateStorageSmartGate(PlatformEnvironmentFacts f)
    {
        if (f.IsVirtualMachine || !f.HasNvmeOrSsd)
        {
            return new("storage.smart", "Armazenamento • Diagnóstico SSD/SMART",
                FeatureGateStatus.DegradedGraceful, "Parcial (Desgaste = N/D)", false,
                f.IsVirtualMachine
                    ? "Disco virtualizado em VM: espaço e integridade de volume disponíveis; contadores físicos SMART/desgaste exibem N/D."
                    : "Unidade sem contador de desgaste SSD/NVMe (ex.: HDD): indicador de desgaste permanece honestamente em N/D.");
        }
        return new("storage.smart", "Armazenamento • Diagnóstico SSD/SMART",
            FeatureGateStatus.Supported, "Suportado", false,
            "Contadores nativos WMI de confiabilidade/SSD disponíveis em modo somente leitura.");
    }

    private static FeatureCompatibilityEntry EvaluateDebloatServicesGate(PlatformEnvironmentFacts f, bool writeAllowed)
    {
        if (!writeAllowed)
            return new("debloat.services", "Debloat • Serviços Seletivos (SCM)", FeatureGateStatus.ReadOnlyOnly, "Somente consulta", false, "Inventário disponível; alterações bloqueadas nesta plataforma.");
        if (f.PolicyManaged)
            return new("debloat.services", "Debloat • Serviços Seletivos (SCM)", FeatureGateStatus.BlockedByPolicy, "Bloqueado por Política", false, "Política corporativa/MDM ativa; serviços exibidos apenas para leitura.");
        return new("debloat.services", "Debloat • Serviços Seletivos (SCM)", FeatureGateStatus.Supported, "Suportado (com CAS)", true,
            "Análise completa via SCM com proteção de serviços críticos, bloqueio de Disabled→Manual e reversão CAS.");
    }

    private static FeatureCompatibilityEntry EvaluateIndependentDriversGate(PlatformEnvironmentFacts f, bool writeAllowed) =>
        new("drivers.independent", "Drivers • Catálogo Independente (0-WUA)",
            writeAllowed ? FeatureGateStatus.Supported : FeatureGateStatus.ReadOnlyOnly,
            writeAllowed ? "Inventário offline + Importação INF/CAT" : "Somente inventário offline",
            writeAllowed,
            "Inventário PnP offline independente do Windows Update; importação local valida catálogo assinado (WTD_CHOICE_CATALOG).");

    private static FeatureCompatibilityEntry EvaluateHibernateGate(PlatformEnvironmentFacts f, bool writeAllowed)
    {
        if (!writeAllowed || f.IsVirtualMachine)
            return new("system.hibernate", "Sistema • Hibernação (R2 opcional)", FeatureGateStatus.ReadOnlyOnly, "Somente diagnóstico", false,
                f.IsVirtualMachine ? "Desabilitado para mutação em VM/Sandbox." : "Bloqueado nesta plataforma.");
        if (f.HasBattery)
            return new("system.hibernate", "Sistema • Hibernação (R2 opcional)", FeatureGateStatus.BlockedByPolicy, "Protegido (Notebook/Bateria)", false,
                "Notebook/bateria detectado: desativação de hibernação bloqueada para evitar perda de dados ao descarregar.");
        return new("system.hibernate", "Sistema • Hibernação (R2 opcional)", FeatureGateStatus.Supported, "Opcional R2 (reversível)", true,
            "Desktop em tomada: diagnóstico disponível e alteração R2 mediante consentimento explícito e snapshot CAS.");
    }

    private static FeatureCompatibilityEntry EvaluateGamingHudGate(PlatformEnvironmentFacts f)
    {
        if (f.IsVirtualMachine || !f.HasDiscreteGpu && f.GpuNames.Count == 0)
            return new("gaming.etw_hud", "Gaming • FPS/Frametime e HUD Externo", FeatureGateStatus.DegradedGraceful, "Passivo (sem GPU 3D)", false,
                "Sem aceleração 3D dedicada (VM/básico): HUD externo abre sem erro exibindo N/D quando não há quadros DXGI.");
        return new("gaming.etw_hud", "Gaming • FPS/Frametime e HUD Externo", FeatureGateStatus.Supported, "Suportado (ETW sem injeção)", false,
            "Captura externa ETW DXGI/D3D9 e PresentMon sem injeção em jogos ou anti-cheat.");
    }

    private static FeatureCompatibilityEntry EvaluateDpiViewportGate(PlatformEnvironmentFacts f)
    {
        int dpi = f.DpiScalePercent <= 0 ? 100 : f.DpiScalePercent;
        bool ok = dpi is >= 100 and <= 250;
        return new("ui.dpi_viewport", "Interface • DPI e Multi-monitor",
            ok ? FeatureGateStatus.Supported : FeatureGateStatus.DegradedGraceful,
            $"{dpi}% DPI • {System.Math.Max(1, f.MonitorCount)} monitor(es)", false,
            "Layout WPF Per-Monitor DPI com sidebar responsiva (222/68 DIP) e mínimo 800×600.");
    }
}
