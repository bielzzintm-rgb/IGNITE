using System.Runtime.InteropServices;
using System.Text;
using Nexcore.Core.Contracts;

namespace Nexcore.Windows.Services;

public sealed record PowerPlanInfo(Guid SchemeGuid, string FriendlyName, bool IsActive, string AvailabilityNote);

public sealed record PowerSettingRow(
    string SettingKey,
    string Label,
    string CurrentValue,
    string ProposedValue,
    string StatusNote);

public sealed record PowerGateCheck(string GateName, bool Passed, string Detail);

public sealed record PowerProfileDiagnostics(
    Guid? ActiveSchemeGuid,
    string ActiveSchemeName,
    bool IsOnAcPower,
    bool HasBattery,
    uint? ProcThrottleMinAc,
    uint? ProcThrottleMaxAc,
    uint? PerfEppAc,
    uint? PerfBoostModeAc,
    uint? CpMinCoresAc,
    uint? CpMaxCoresAc,
    IReadOnlyList<PowerPlanInfo> Plans,
    IReadOnlyList<PowerSettingRow> MaximumAcPreviewRows,
    IReadOnlyList<PowerGateCheck> MaximumAcGates,
    bool MaximumAcApprovedForApply,
    string MaximumAcStatusSummary,
    string CoreParkingSummary,
    bool CoreParkingCandidateReady);

/// <summary>
/// Native Win32 PowrProf.dll reader for Windows Power Plans, Maximum Performance (AC) candidate preview (CP02),
/// and separate Core Parking preview (CP01) (AC63, AC65, docs/28_CPU_POWER_PROFILES.md).
/// Strictly read-only by default; never alters DC/battery settings, voltage, MSRs, or thermal limits.
/// </summary>
public sealed class PowerPlanService
{
    private const uint AccessScheme = 16;

    // GUID_PROCESSOR_SETTINGS_SUBGROUP & GUID_SLEEP_SUBGROUP (verified via Windows powercfg /qh)
    private static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid SubSleep = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    // PROCTHROTTLEMIN, PROCTHROTTLEMAX, PERFEPP (fixed real Windows GUID ...6863!), PERFBOOSTMODE, CPMINCORES, CPMAXCORES
    private static readonly Guid SettingProcMin = new("893dee8e-2bef-41e0-89c6-b55d0929964c");
    private static readonly Guid SettingProcMax = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    private static readonly Guid SettingPerfEpp = new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");
    private static readonly Guid SettingPerfBoost = new("be337238-0d82-4146-a960-4f3749d470c7");
    private static readonly Guid SettingCpMinCores = new("0cc5b647-c1df-4637-891a-dec35c318583");
    private static readonly Guid SettingCpMaxCores = new("ea062031-0e34-4ff1-9b6d-eb1059334028");
    private static readonly Guid SettingStandbyIdle = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
    private static readonly Guid SettingHibernateIdle = new("9d7815a6-7ee4-497e-8888-515a05f02364");

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(
        nint rootPowerKey, nint schemeGuid, nint subGroupOfPowerSettingsGuid,
        uint accessFlags, uint index, nint buffer, ref uint bufferSize);

    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
    private static extern uint PowerReadFriendlyName(
        nint rootPowerKey, ref Guid schemeGuid, nint subGroupOfPowerSettingsGuid,
        nint powerSettingGuid, byte[]? buffer, ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(
        nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid, out uint acValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerDuplicateScheme(nint rootPowerKey, ref Guid sourceSchemeGuid, out nint destinationSchemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteACValueIndex(
        nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid, uint acValueIndex);

    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
    private static extern uint PowerWriteFriendlyName(
        nint rootPowerKey, ref Guid schemeGuid, nint subGroupOfPowerSettingsGuid,
        nint powerSettingGuid, byte[] buffer, uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerDeleteScheme(nint rootPowerKey, ref Guid schemeGuid);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint hMem);

    public Guid? GetActivePlanGuid()
    {
        nint ptr = nint.Zero;
        try
        {
            uint res = PowerGetActiveScheme(nint.Zero, out ptr);
            if (res == 0 && ptr != nint.Zero)
            {
                return Marshal.PtrToStructure<Guid>(ptr);
            }
        }
        catch { /* fallback */ }
        finally
        {
            if (ptr != nint.Zero) LocalFree(ptr);
        }
        return null;
    }

    public IReadOnlyList<PowerPlanInfo> EnumeratePlans()
    {
        var plans = new List<PowerPlanInfo>();
        Guid? active = GetActivePlanGuid();

        uint index = 0;
        nint guidBuf = Marshal.AllocHGlobal(16);
        try
        {
            while (index < 64)
            {
                uint size = 16;
                uint res = PowerEnumerate(nint.Zero, nint.Zero, nint.Zero, AccessScheme, index, guidBuf, ref size);
                if (res != 0) break;

                Guid guid = Marshal.PtrToStructure<Guid>(guidBuf);
                string name = ReadFriendlyName(guid);
                bool isActive = active.HasValue && active.Value == guid;
                plans.Add(new PowerPlanInfo(guid, name, isActive, "Disponível (plano nativo Windows)"));
                index++;
            }
        }
        catch
        {
            // Return whatever was enumerated safely
        }
        finally
        {
            Marshal.FreeHGlobal(guidBuf);
        }

        return plans;
    }

    /// <summary>
    /// Builds full IGNITE 3.1 read-only diagnostics for CP02 (Power Profiles) and CP01 (Core Parking).
    /// Evaluates the 9 Maximum AC gates honestly; defaults to preview-only because power_profiles.json has approved_profiles=[].
    /// </summary>
    public PowerProfileDiagnostics InspectDiagnostics(
        bool hasConflictingOptimizers = false,
        bool journalReady = true,
        bool physicalHomologated = false)
    {
        var plans = EnumeratePlans();
        Guid? activeGuid = GetActivePlanGuid();
        string activeName = plans.FirstOrDefault(p => p.IsActive)?.FriendlyName
            ?? (activeGuid.HasValue ? ReadFriendlyName(activeGuid.Value) : "N/D");

        // Fail-closed: AC mains is true ONLY when GetSystemPowerStatus succeeds and ACLineStatus == 1 (Online)
        bool isAc = false;
        bool hasBattery = false;
        if (GetSystemPowerStatus(out var powerStatus))
        {
            isAc = powerStatus.ACLineStatus == 1;
            hasBattery = (powerStatus.BatteryFlag & 128) == 0 && powerStatus.BatteryFlag != 255;
        }

        bool oemPermits = !IsActivePowerSchemeLockedByPolicy();

        uint? procMin = activeGuid.HasValue ? ReadAcIndex(activeGuid.Value, SettingProcMin) : null;
        uint? procMax = activeGuid.HasValue ? ReadAcIndex(activeGuid.Value, SettingProcMax) : null;
        uint? perfEpp = activeGuid.HasValue ? ReadAcIndex(activeGuid.Value, SettingPerfEpp) : null;
        uint? perfBoost = activeGuid.HasValue ? ReadAcIndex(activeGuid.Value, SettingPerfBoost) : null;
        uint? cpMin = activeGuid.HasValue ? ReadAcIndex(activeGuid.Value, SettingCpMinCores) : null;
        uint? cpMax = activeGuid.HasValue ? ReadAcIndex(activeGuid.Value, SettingCpMaxCores) : null;
        uint? standbyAcSec = activeGuid.HasValue ? ReadAcIndexInSubgroup(activeGuid.Value, SubSleep, SettingStandbyIdle) : null;
        uint? hibernateAcSec = activeGuid.HasValue ? ReadAcIndexInSubgroup(activeGuid.Value, SubSleep, SettingHibernateIdle) : null;

        bool minSupported = procMin.HasValue;
        bool maxSupported = procMax.HasValue;
        bool eppSupported = perfEpp.HasValue;

        // Evaluate official IGNITE 3.1 capability contract (never includes CPMINCORES in Maximum AC)
        var cap = new MaximumPowerCapability(
            AcMains: isAc,
            OemPermits: oemPermits,
            Homologated: physicalHomologated,
            KnownLimits: false, // Thermal/power limits require verified sensor/platform limits
            NoConflict: !hasConflictingOptimizers,
            MinSupports100: minSupported,
            MaxSupports100: maxSupported,
            EppSupports0: eppSupported,
            JournalReady: journalReady);

        var approvedPreview = IgnitePolicyContracts.BuildMaximumAcPreview(cap);

        var gates = new List<PowerGateCheck>
        {
            new("Conectado na tomada", isAc, isAc ? "Conectado à energia elétrica" : "Na bateria — ajustes de desempenho máximo ficam bloqueados para economizar carga"),
            new("Controles de energia disponíveis", minSupported && maxSupported,
                $"Mínimo: {(procMin.HasValue ? procMin + "%" : "N/D")} • Máximo: {(procMax.HasValue ? procMax + "%" : "N/D")} • Preferência de desempenho: {(perfEpp.HasValue ? perfEpp.Value.ToString() : "N/D")}"),
            new("Sem conflito com outros otimizadores", !hasConflictingOptimizers,
                hasConflictingOptimizers ? "Outro otimizador ativo detectado no momento" : "Nenhum programa concorrente detectado"),
            new("Histórico de restauração pronto", journalReady, journalReady ? "Cópia de segurança ativa para desfazer alterações" : "Histórico indisponível"),
            new("Monitoramento de temperatura do processador", false, "Sem sensor oficial de temperatura do processador; o modo agressivo fica protegido"),
            new("Status de liberação", physicalHomologated,
                physicalHomologated ? "Liberado neste computador" : "Em modo de visualização — use CPU > Boost de fábrica para ajustes adaptativos seguros")
        };

        var previewRows = new List<PowerSettingRow>
        {
            new("PROCTHROTTLEMIN", "Desempenho mínimo do processador (na tomada)", procMin.HasValue ? $"{procMin}%" : "N/D", "100%", minSupported ? "Compatível" : "Indisponível"),
            new("PROCTHROTTLEMAX", "Desempenho máximo do processador (na tomada)", procMax.HasValue ? $"{procMax}%" : "N/D", "100%", maxSupported ? "Compatível" : "Indisponível"),
            new("PERFEPP", "Preferência de energia (0 = foco em desempenho)", perfEpp.HasValue ? perfEpp.Value.ToString() : "N/D", "0", eppSupported ? "Compatível" : "Não exposto neste processador"),
            new("PERFBOOSTMODE", "Modo turbo de fábrica", FormatBoostMode(perfBoost), "Manter padrão de fábrica", "Sem overclock arriscado"),
            new("STANDBYIDLE", "Suspensão automática (na tomada)", FormatSleepTimeout(standbyAcSec), "Preservada", $"Hibernação automática: {FormatSleepTimeout(hibernateAcSec)}"),
            new("DC_AND_PARKING", "Uso na bateria e estacionamento de núcleos", "Sem alteração", "Sem alteração", "Ajustado separadamente em CPU > Estacionamento")
        };

        string maxSummary = approvedPreview is not null
            ? "Prévia pronta: cria uma cópia segura do plano atual (somente na tomada, preservando bateria e núcleos)."
            : "Visualização pronta. O perfil Máximo desempenho exige sensor de temperatura válido; para uso diário, aplique os perfis seguros em CPU > Boost de fábrica.";

        // Fail-closed per catalog/power_profiles.json ("CPMAXCORES": "must support 100 or block")
        bool cpReady = isAc && oemPermits && cpMin.HasValue && cpMax.HasValue && cpMax.Value >= 100 &&
                       !hasConflictingOptimizers && journalReady && physicalHomologated;
        string cpSummary = cpMin.HasValue
            ? $"Núcleos sempre ativos hoje: {cpMin}% • Limite máximo: {(cpMax.HasValue ? cpMax + "%" : "N/D")} • Proposta: 100% na tomada (somente após sua confirmação)."
            : "Este plano de energia não expõe o controle de estacionamento de núcleos; exibição apenas para acompanhamento.";

        return new PowerProfileDiagnostics(
            activeGuid,
            activeName,
            isAc,
            hasBattery,
            procMin,
            procMax,
            perfEpp,
            perfBoost,
            cpMin,
            cpMax,
            plans,
            previewRows,
            gates,
            approvedPreview is not null,
            maxSummary,
            cpSummary,
            cpReady);
    }

    private static bool IsActivePowerSchemeLockedByPolicy()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Power\PowerSettings", writable: false);
            return key?.GetValue("ActivePowerScheme") is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    private static uint? ReadAcIndex(Guid schemeGuid, Guid settingGuid) =>
        ReadAcIndexInSubgroup(schemeGuid, SubProcessor, settingGuid);

    private static uint? ReadAcIndexInSubgroup(Guid schemeGuid, Guid subgroupGuid, Guid settingGuid)
    {
        try
        {
            Guid sub = subgroupGuid;
            Guid setting = settingGuid;
            uint res = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref setting, out uint val);
            return res == 0 ? val : null;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatSleepTimeout(uint? seconds)
    {
        if (!seconds.HasValue) return "N/D";
        if (seconds.Value == 0) return "Nunca";
        if (seconds.Value < 60) return $"{seconds.Value} seg";
        uint mins = seconds.Value / 60;
        if (mins < 60) return $"{mins} min";
        uint hrs = mins / 60;
        uint rem = mins % 60;
        return rem == 0 ? $"{hrs} h" : $"{hrs} h {rem} min";
    }

    private static string FormatBoostMode(uint? mode) => mode switch
    {
        0 => "Desativado (0)",
        1 => "Habilitado (1)",
        2 => "Agressivo (2)",
        3 => "Eficiente habilitado (3)",
        4 => "Eficiente agressivo (4)",
        null => "N/D",
        _ => $"Modo {mode}"
    };

    private static string ReadFriendlyName(Guid schemeGuid)
    {
        uint size = 0;
        uint res = PowerReadFriendlyName(nint.Zero, ref schemeGuid, nint.Zero, nint.Zero, null, ref size);
        if (res != 0 || size == 0 || size > 4096) return schemeGuid.ToString();

        byte[] buffer = new byte[size];
        res = PowerReadFriendlyName(nint.Zero, ref schemeGuid, nint.Zero, nint.Zero, buffer, ref size);
        if (res != 0) return schemeGuid.ToString();

        return Encoding.Unicode.GetString(buffer).TrimEnd('\0').Trim();
    }

    public sealed record PowerMutationOutcome(
        bool Succeeded,
        bool VerifiedByReadback,
        ActionLifecycleState State,
        Guid? PreviousSchemeGuid,
        Guid? AppliedSchemeGuid,
        string? BeforeValue,
        string? AfterValue,
        string Summary);

    /// <summary>
    /// Switches active Windows power plan via native PowrProf.dll with optional Compare-and-Swap guard
    /// and mandatory independent post-write readback (AC04, AC63).
    /// </summary>
    public PowerMutationOutcome SwitchActivePlanVerified(
        Guid targetSchemeGuid,
        Guid? expectedCurrentSchemeGuid = null,
        bool hasConflictingOptimizers = false)
    {
        if (hasConflictingOptimizers)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Conflito detectado com outro otimizador ativo; troca de plano suspensa.");
        }

        if (IsActivePowerSchemeLockedByPolicy())
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Política corporativa/MDM ActivePowerScheme bloqueia alteração de plano de energia.");
        }

        Guid? before = GetActivePlanGuid();
        if (before is null)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, null, null, null, null,
                "Não foi possível ler o plano de energia ativo antes da operação.");
        }

        if (expectedCurrentSchemeGuid.HasValue && before.Value != expectedCurrentSchemeGuid.Value)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Drifted, before, null,
                before.Value.ToString("D"), null,
                $"Compare-and-Swap falhou: plano atual ({before.Value:D}) difere do esperado ({expectedCurrentSchemeGuid.Value:D}).");
        }

        var plans = EnumeratePlans();
        if (!plans.Any(p => p.SchemeGuid == targetSchemeGuid))
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Unavailable, before, null,
                before.Value.ToString("D"), null,
                $"Plano de energia alvo ({targetSchemeGuid:D}) não existe neste sistema.");
        }

        Guid target = targetSchemeGuid;
        uint rc = PowerSetActiveScheme(nint.Zero, ref target);
        if (rc != 0)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                before.Value.ToString("D"), null,
                $"PowerSetActiveScheme falhou com código Win32 {rc}.");
        }

        Guid? readback = GetActivePlanGuid();
        bool verified = readback.HasValue && readback.Value == targetSchemeGuid;
        string targetName = ReadFriendlyName(targetSchemeGuid);

        return new PowerMutationOutcome(
            verified,
            verified,
            verified ? ActionLifecycleState.Persisted : ActionLifecycleState.Failed,
            before,
            readback,
            before.Value.ToString("D"),
            readback?.ToString("D"),
            verified
                ? $"Plano '{targetName}' ativado e confirmado por leitura independente ({readback:D})."
                : $"Escrita executada mas readback retornou {readback?.ToString("D") ?? "N/D"}.");
    }

    /// <summary>
    /// Applies IGNITE Maximum Performance (AC only) by cloning a supported scheme, writing PROCTHROTTLEMIN=100,
    /// PROCTHROTTLEMAX=100, PERFEPP=0 on AC ONLY (DC/battery untouched, factory boost preserved, parking untouched),
    /// activating it, and verifying every written value via independent readback (CP02, AC63, AC65, P0-1/B06 hardened).
    /// </summary>
    public PowerMutationOutcome ApplyMaximumAcProfileVerified(
        bool hasConflictingOptimizers = false,
        bool verifiedThermalTelemetry = false)
    {
        if (!verifiedThermalTelemetry)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Preset agressivo Máximo desempenho (CA) bloqueado (B06/P0-1): requer telemetria térmica real confiável via NativeCpuBoostService.");
        }

        if (hasConflictingOptimizers)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Conflito detectado com otimizador externo; perfil Máximo desempenho (CA) bloqueado.");
        }

        if (IsActivePowerSchemeLockedByPolicy())
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Política ActivePowerScheme impede modificação do plano de energia.");
        }

        if (!GetSystemPowerStatus(out var pwr) || pwr.ACLineStatus != 1)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Fonte CA não confirmada (bateria ativa ou status indisponível); perfil Máximo desempenho exige CA.");
        }

        Guid? before = GetActivePlanGuid();
        if (before is null)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, null, null, null, null,
                "Plano ativo indisponível antes da clonagem.");
        }

        Guid source = before.Value;
        nint destPtr = nint.Zero;
        Guid clonedGuid = Guid.Empty;
        try
        {
            uint dupRc = PowerDuplicateScheme(nint.Zero, ref source, out destPtr);
            if (dupRc != 0 || destPtr == nint.Zero)
            {
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    before.Value.ToString("D"), null,
                    $"PowerDuplicateScheme falhou com código Win32 {dupRc} (verifique privilégios).");
            }

            clonedGuid = Marshal.PtrToStructure<Guid>(destPtr);
            LocalFree(destPtr);
            destPtr = nint.Zero;

            byte[] nameBytes = Encoding.Unicode.GetBytes("IGNITE Máximo Desempenho (CA)\0");
            _ = PowerWriteFriendlyName(nint.Zero, ref clonedGuid, nint.Zero, nint.Zero, nameBytes, (uint)nameBytes.Length);

            Guid sub = SubProcessor;
            Guid sMin = SettingProcMin;
            Guid sMax = SettingProcMax;
            Guid sEpp = SettingPerfEpp;

            uint rc1 = PowerWriteACValueIndex(nint.Zero, ref clonedGuid, ref sub, ref sMin, 100);
            uint rc2 = PowerWriteACValueIndex(nint.Zero, ref clonedGuid, ref sub, ref sMax, 100);
            uint rc3 = PowerWriteACValueIndex(nint.Zero, ref clonedGuid, ref sub, ref sEpp, 0);
            if (rc1 != 0 || rc2 != 0 || rc3 != 0)
            {
                _ = PowerDeleteScheme(nint.Zero, ref clonedGuid);
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    before.Value.ToString("D"), null,
                    $"PowerWriteACValueIndex falhou (min={rc1}, max={rc2}, epp={rc3}); clone removido.");
            }

            uint actRc = PowerSetActiveScheme(nint.Zero, ref clonedGuid);
            if (actRc != 0)
            {
                _ = PowerDeleteScheme(nint.Zero, ref clonedGuid);
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    before.Value.ToString("D"), null,
                    $"PowerSetActiveScheme falhou ({actRc}); clone removido.");
            }

            Guid? readActive = GetActivePlanGuid();
            uint? readMin = ReadAcIndex(clonedGuid, SettingProcMin);
            uint? readMax = ReadAcIndex(clonedGuid, SettingProcMax);
            uint? readEpp = ReadAcIndex(clonedGuid, SettingPerfEpp);

            bool verified = readActive == clonedGuid && readMin == 100 && readMax == 100 && readEpp == 0;
            if (!verified)
            {
                Guid restore = before.Value;
                _ = PowerSetActiveScheme(nint.Zero, ref restore);
                _ = PowerDeleteScheme(nint.Zero, ref clonedGuid);
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    before.Value.ToString("D"), null,
                    $"Readback divergiu (active={readActive}, min={readMin}, max={readMax}, epp={readEpp}); revertido ao plano anterior.");
            }

            return new PowerMutationOutcome(
                true, true, ActionLifecycleState.Persisted, before, clonedGuid,
                $"Scheme={before.Value:D}",
                $"Scheme={clonedGuid:D};PROCTHROTTLEMIN=100;PROCTHROTTLEMAX=100;PERFEPP=0",
                $"Perfil clonado e verificado por readback (CA): min=100%, max=100%, EPP=0, boost de fábrica e bateria intactos.");
        }
        finally
        {
            if (destPtr != nint.Zero) LocalFree(destPtr);
        }
    }

    /// <summary>
    /// Applies explicit Core Parking AC unpark (CPMINCORES=100) by CLONING the active AC scheme (never mutating OEM plan in-place),
    /// failing closed when CPMAXCORES is missing or &lt; target, checking GPO lock, and verifying readback (H-11, CP01, AC62, AC65).
    /// </summary>
    public PowerMutationOutcome ApplyCoreParkingProfileVerified(uint targetMinUnparkedPercent = 100, bool hasConflictingOptimizers = false)
    {
        if (hasConflictingOptimizers)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Conflito detectado com otimizador externo; alteração de estacionamento suspensa.");
        }

        if (IsActivePowerSchemeLockedByPolicy())
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Política corporativa/MDM ActivePowerScheme bloqueia modificação do plano de energia.");
        }

        if (!GetSystemPowerStatus(out var pwr) || pwr.ACLineStatus != 1)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, null, null, null, null,
                "Estacionamento de núcleos (CP01) exige alimentação CA conectada.");
        }

        Guid? before = GetActivePlanGuid();
        if (before is null)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, null, null, null, null,
                "Plano ativo indisponível.");
        }

        uint clampedTarget = Math.Clamp(targetMinUnparkedPercent, 5u, 100u);
        uint? beforeMin = ReadAcIndex(before.Value, SettingCpMinCores);
        uint? maxCores = ReadAcIndex(before.Value, SettingCpMaxCores);

        // H-11 fix: fail CLOSED when CPMAXCORES is null/unreadable or < clampedTarget
        if (!maxCores.HasValue || maxCores.Value < clampedTarget)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Blocked, before, null,
                $"Scheme={before.Value:D};CPMinCores={beforeMin?.ToString() ?? "N/D"}", null,
                $"CPMaxCores ({maxCores?.ToString() ?? "N/D"}%) não confirmado >= {clampedTarget}%; operação bloqueada fail-closed.");
        }

        // Clone scheme so OEM plan is NEVER mutated in-place (catalog/actions.json)
        Guid source = before.Value;
        nint destPtr = nint.Zero;
        try
        {
            uint dupRc = PowerDuplicateScheme(nint.Zero, ref source, out destPtr);
            if (dupRc != 0 || destPtr == nint.Zero)
            {
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    $"Scheme={before.Value:D};CPMinCores={beforeMin?.ToString() ?? "N/D"}", null,
                    $"PowerDuplicateScheme falhou com código Win32 {dupRc}.");
            }

            Guid cloned = Marshal.PtrToStructure<Guid>(destPtr);
            LocalFree(destPtr);
            destPtr = nint.Zero;

            byte[] nameBytes = Encoding.Unicode.GetBytes("IGNITE Core Parking (CA)\0");
            _ = PowerWriteFriendlyName(nint.Zero, ref cloned, nint.Zero, nint.Zero, nameBytes, (uint)nameBytes.Length);

            Guid sub = SubProcessor;
            Guid setting = SettingCpMinCores;
            uint rc = PowerWriteACValueIndex(nint.Zero, ref cloned, ref sub, ref setting, clampedTarget);
            if (rc != 0)
            {
                _ = PowerDeleteScheme(nint.Zero, ref cloned);
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    $"Scheme={before.Value:D};CPMinCores={beforeMin?.ToString() ?? "N/D"}", null,
                    $"PowerWriteACValueIndex(CPMINCORES) falhou com código Win32 {rc}; clone removido.");
            }

            uint actRc = PowerSetActiveScheme(nint.Zero, ref cloned);
            if (actRc != 0)
            {
                _ = PowerDeleteScheme(nint.Zero, ref cloned);
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    $"Scheme={before.Value:D};CPMinCores={beforeMin?.ToString() ?? "N/D"}", null,
                    $"PowerSetActiveScheme falhou ({actRc}); clone removido.");
            }

            Guid? readActive = GetActivePlanGuid();
            uint? readback = ReadAcIndex(cloned, SettingCpMinCores);
            bool verified = readActive == cloned && readback.HasValue && readback.Value == clampedTarget;
            if (!verified)
            {
                Guid restore = before.Value;
                _ = PowerSetActiveScheme(nint.Zero, ref restore);
                _ = PowerDeleteScheme(nint.Zero, ref cloned);
                return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, before, null,
                    $"Scheme={before.Value:D};CPMinCores={beforeMin?.ToString() ?? "N/D"}", null,
                    $"Readback divergiu (active={readActive}, CPMinCores={readback?.ToString() ?? "N/D"}%); revertido ao plano anterior.");
            }

            return new PowerMutationOutcome(
                true, true, ActionLifecycleState.Persisted, before, cloned,
                $"Scheme={before.Value:D};CPMinCores={beforeMin?.ToString() ?? "N/D"}",
                $"Scheme={cloned:D};CPMinCores={readback}",
                $"Plano clonado com CPMinCores (CA)={readback}% ativado e confirmado via readback (plano OEM original preservado).");
        }
        finally
        {
            if (destPtr != nint.Zero) LocalFree(destPtr);
        }
    }

    /// <summary>
    /// Compare-and-Swap rollback for power plan switches or cloned IGNITE schemes.
    /// </summary>
    public PowerMutationOutcome RollbackPlanCompareAndSwap(
        Guid previousSchemeGuid,
        Guid expectedAppliedSchemeGuid,
        bool deleteClonedScheme = false)
    {
        Guid? current = GetActivePlanGuid();
        if (current is null)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, current, null, null, null,
                "Não foi possível ler plano atual para Compare-and-Swap.");
        }

        if (current.Value != expectedAppliedSchemeGuid)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Drifted, current, null,
                current.Value.ToString("D"), previousSchemeGuid.ToString("D"),
                $"Drift detectado: plano atual ({current.Value:D}) já foi modificado externamente (esperado {expectedAppliedSchemeGuid:D}); rollback automático suspenso.");
        }

        Guid restore = previousSchemeGuid;
        uint rc = PowerSetActiveScheme(nint.Zero, ref restore);
        if (rc != 0)
        {
            return new PowerMutationOutcome(false, false, ActionLifecycleState.Failed, current, null,
                current.Value.ToString("D"), null,
                $"Falha ao restaurar plano anterior ({previousSchemeGuid:D}), código Win32 {rc}.");
        }

        if (deleteClonedScheme && expectedAppliedSchemeGuid != previousSchemeGuid)
        {
            Guid del = expectedAppliedSchemeGuid;
            _ = PowerDeleteScheme(nint.Zero, ref del);
        }

        Guid? readback = GetActivePlanGuid();
        bool verified = readback.HasValue && readback.Value == previousSchemeGuid;
        return new PowerMutationOutcome(
            verified,
            verified,
            verified ? ActionLifecycleState.RolledBack : ActionLifecycleState.Failed,
            current,
            readback,
            current.Value.ToString("D"),
            readback?.ToString("D"),
            verified
                ? $"Plano anterior ({ReadFriendlyName(previousSchemeGuid)}) restaurado com Compare-and-Swap verificado."
                : $"Restauração não confirmada por readback ({readback?.ToString("D") ?? "N/D"}).");
    }
}
