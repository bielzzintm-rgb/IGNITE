using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public enum CpuBoostPresetKind
{
    BalancedOem,
    AdaptiveAc,
    MaximumAc,
    FactoryBoostAc
}

/// <summary>
/// B06 fix: Dedicated thermal sensor reading strictly decoupled from WHEA and PowrProf index support.
/// </summary>
public sealed record ThermalTelemetryReading(
    bool Available,
    double? Celsius,
    string Source,
    DateTimeOffset CapturedUtc,
    double SafetyCeilingCelsius = 90.0)
{
    public bool IsFreshAndSafe(DateTimeOffset nowUtc) =>
        Available
        && Celsius.HasValue
        && double.IsFinite(Celsius.Value)
        && Celsius.Value > 0.0
        && Celsius.Value < SafetyCeilingCelsius
        && (nowUtc - CapturedUtc).TotalSeconds is >= -5.0 and <= 15.0;

    public static ThermalTelemetryReading Unavailable(string source = "Sem sensor térmico oficial disponível") =>
        new(false, null, source, DateTimeOffset.MinValue);
}

public sealed record CpuBoostCapabilityReport(
    bool IsOnAcPower,
    bool IsBatteryPresent,
    Guid ActiveSchemeGuid,
    string ActiveSchemeName,
    Guid? ManagedCloneGuid,
    string ManagedOriginName,
    PowerProfileValues CurrentValues,
    PowerProfileValues OemBaselineValues,
    bool SupportsThrottleMinMax,
    bool SupportsEpp,
    bool SupportsParkingMin,
    bool HasRecentWheaErrors,
    int RecentWheaCount,
    bool SensorHealthy,
    bool ManagedByPolicy,
    string CapabilitySummary,
    DateTimeOffset CapturedUtc,
    bool SupportsBoostMode = false,
    bool SupportsFreqCap = false,
    bool WheaHealthy = false,
    bool ThermalTelemetryHealthy = false,
    string ThermalSourceLabel = "N/D (sem sensor térmico oficial)",
    double? ObservedThermalCelsius = null);

public sealed record CpuBoostPreviewItem(
    string SettingName,
    string CurrentValue,
    string ProposedValue,
    string Condition);

public sealed record CpuBoostPreview(
    CpuBoostPresetKind Preset,
    string PresetTitle,
    bool IsEligible,
    string EligibilityReason,
    IReadOnlyList<CpuBoostPreviewItem> Changes,
    string PolicyStatement,
    string RollbackNote);

public sealed record WindowsPowerSchemeOption(
    Guid SchemeGuid,
    string FriendlyName,
    bool IsActive)
{
    public override string ToString() => IsActive ? $"{FriendlyName} (ativo)" : FriendlyName;
}

public sealed record OfficialCpuFactorySpec(
    string MatchedSku,
    double? BaseGhz,
    double? FactoryMaxBoostGhz,
    string SourceLabel,
    bool IsCatalogMatched);

public sealed record PowerPlanComparisonRow(
    string SettingLabel,
    string ActivePlanAcDc,
    string ReferencePlanAcDc,
    string DiagnosticNote);

public sealed record PowerPlanComparisonReport(
    string ActivePlanName,
    string ReferencePlanName,
    OfficialCpuFactorySpec FactorySpec,
    string BoostDiagnosticSummary,
    IReadOnlyList<PowerPlanComparisonRow> Rows,
    DateTimeOffset CapturedUtc);

public sealed record CpuBoostOperationResult(
    bool Succeeded,
    ActionLifecycleState LifecycleState,
    Guid? ActiveSchemeGuid,
    PowerProfileValues? ReadbackValues,
    string Summary,
    string? SnapshotId = null);

/// <summary>
/// IGNITE 5.5 Native CPU Boost via Win32 PowrProf (AC177-AC185, hardened for P0-4 &amp; P2-2).
/// - Persists immutable original OEM scheme GUID + baseline values separately from clone preset transitions.
/// - Verifies clone existence via Win32 error code (TryReadFriendlyName), never treating GUID fallback string as valid.
/// - Restores both scheme GUID AND full AC/EPP values on CAS rollback with complete readback verification.
/// - Allows BalancedOem recovery even when WHEA errors exist; treats EventLog failures and unknown battery AC state fail-closed.
/// </summary>
public sealed class NativeCpuBoostService
{
    private const string OemBaselineScope = "cpu_boost_oem_baseline";
    private const string BoostLedgerScope = "cpu_boost_powrprof";

    private static readonly Guid SubgroupProcessor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid SettingProcThrottleMin = new("893dee8e-2bef-41e0-89c6-b55d0929964c");
    private static readonly Guid SettingProcThrottleMax = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    private static readonly Guid SettingPerfEpp = new("36687f9e-e3a5-4dbf-b1dc-15eb381c50a3");
    private static readonly Guid SettingPerfBoostMode = new("be337238-0d82-4146-a960-4f3749d470c7");
    private static readonly Guid SettingPerfBoostPol = new("45bcc044-d885-43e2-8605-ee0ec6e96b59");
    private static readonly Guid SettingProcFreqMax = new("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
    private static readonly Guid SettingCoreParkMinCores = new("0cc5b647-c1df-4637-891a-dec35c318583");
    private static readonly Guid GuidBalancedScheme = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    private const uint ErrorSuccess = 0;
    private const uint AccessScheme = 16;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LocalFree(nint hMem);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerDuplicateScheme(nint rootPowerKey, ref Guid sourceSchemeGuid, out nint destinationSchemeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerReadACValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, out uint acValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerReadDCValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, out uint dcValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerWriteACValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, uint acValueIndex);

    [DllImport("powrprof.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint PowerWriteFriendlyName(nint rootPowerKey, ref Guid schemeGuid, nint subGroupGuid, nint settingGuid, byte[] buffer, uint bufferSize);

    [DllImport("powrprof.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint PowerReadFriendlyName(nint rootPowerKey, ref Guid schemeGuid, nint subGroupGuid, nint settingGuid, byte[]? buffer, ref uint bufferSize);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerEnumerate(nint rootPowerKey, nint schemeGuid, nint subGroupOfPowerSettingsGuid, uint accessFlags, uint index, byte[]? buffer, ref uint bufferSize);

    private readonly RecoveryJournalStore _journal;
    private readonly Func<ThermalTelemetryReading>? _thermalProvider;

    public NativeCpuBoostService(
        RecoveryJournalStore journal,
        Func<ThermalTelemetryReading>? thermalProvider = null)
    {
        _journal = journal;
        _thermalProvider = thermalProvider;
    }

    /// <summary>
    /// AC230: Official manufacturer base &amp; factory boost ceiling lookup (distinct from observed clock; never promises constant boost).
    /// </summary>
    public static OfficialCpuFactorySpec ResolveOfficialCpuFactorySpec(string? cpuName)
    {
        string name = (cpuName ?? "").Trim();
        (string Token, string Sku, double BaseGhz, double BoostGhz, string Source)[] known =
        [
            ("Ryzen 5 5500", "AMD Ryzen 5 5500", 3.60, 4.20, "Especificação oficial AMD (Precision Boost 2)"),
            ("Ryzen 5 2600X", "AMD Ryzen 5 2600X", 3.60, 4.20, "Especificação oficial AMD"),
            ("Ryzen 5 2600", "AMD Ryzen 5 2600", 3.40, 3.90, "Especificação oficial AMD (Precision Boost 2)"),
            ("Ryzen 5 3600", "AMD Ryzen 5 3600", 3.60, 4.20, "Especificação oficial AMD"),
            ("Ryzen 5 5600X", "AMD Ryzen 5 5600X", 3.70, 4.60, "Especificação oficial AMD"),
            ("Ryzen 5 5600", "AMD Ryzen 5 5600", 3.50, 4.40, "Especificação oficial AMD"),
            ("Ryzen 7 5700X3D", "AMD Ryzen 7 5700X3D", 3.00, 4.10, "Especificação oficial AMD"),
            ("Ryzen 7 5700X", "AMD Ryzen 7 5700X", 3.40, 4.60, "Especificação oficial AMD"),
            ("Ryzen 7 5800X3D", "AMD Ryzen 7 5800X3D", 3.40, 4.50, "Especificação oficial AMD"),
            ("Ryzen 5 7600", "AMD Ryzen 5 7600", 3.80, 5.10, "Especificação oficial AMD"),
            ("Ryzen 7 7800X3D", "AMD Ryzen 7 7800X3D", 4.20, 5.00, "Especificação oficial AMD"),
            ("i5-12400", "Intel Core i5-12400", 2.50, 4.40, "Especificação oficial Intel ARK"),
            ("i5-13400", "Intel Core i5-13400", 2.50, 4.60, "Especificação oficial Intel ARK"),
            ("i7-12700K", "Intel Core i7-12700K", 3.60, 5.00, "Especificação oficial Intel ARK")
        ];

        foreach (var k in known)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(
                name,
                $@"(?<![A-Za-z0-9]){System.Text.RegularExpressions.Regex.Escape(k.Token)}(?![A-Za-z0-9])",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                return new OfficialCpuFactorySpec(k.Sku, k.BaseGhz, k.BoostGhz, k.Source, true);
            }
        }

        return new OfficialCpuFactorySpec(
            string.IsNullOrWhiteSpace(name) ? "Processador não identificado" : name,
            BaseGhz: null,
            FactoryMaxBoostGhz: null,
            SourceLabel: "SKU não catalogado localmente (sem estimativa inventada)",
            IsCatalogMatched: false);
    }

    /// <summary>
    /// AC231: Enumerates all existing Windows power schemes (including any Quick CPU plan already present on the PC) read-only.
    /// </summary>
    public IReadOnlyList<WindowsPowerSchemeOption> EnumerateAllPowerSchemes()
    {
        var list = new List<WindowsPowerSchemeOption>();
        Guid active = ReadActiveSchemeGuid() ?? Guid.Empty;
        for (uint idx = 0; idx < 64; idx++)
        {
            uint size = 16;
            byte[] buf = new byte[16];
            uint rc = PowerEnumerate(nint.Zero, nint.Zero, nint.Zero, AccessScheme, idx, buf, ref size);
            if (rc != ErrorSuccess) break;
            var guid = new Guid(buf);
            string friendly = TryReadFriendlyName(guid, out string n) ? n : guid.ToString("D");
            list.Add(new WindowsPowerSchemeOption(guid, friendly, guid == active));
        }
        return list;
    }

    /// <summary>
    /// AC231–AC232 (power.profile.compare): Read-only side-by-side comparison between Active Plan and Reference Plan
    /// (e.g. Quick CPU plan on the machine) across AC/DC, PERFBOOSTMODE, PERFBOOSTPOL, PROCFREQMAX, EPP, and Core Parking.
    /// </summary>
    public PowerPlanComparisonReport CompareActiveWithReferencePlan(Guid? referenceSchemeGuid, string? cpuName)
    {
        var spec = ResolveOfficialCpuFactorySpec(cpuName);
        Guid activeGuid = ReadActiveSchemeGuid() ?? GuidBalancedScheme;
        string activeName = TryReadFriendlyName(activeGuid, out string an) ? an : activeGuid.ToString("D");

        var aVals = ReadSchemeValues(activeGuid, out bool aSupThr, out bool aSupEpp, out bool aSupPark);
        ReadExtendedBoostSettings(activeGuid, out uint? aBoostAc, out uint? aBoostDc, out uint? aPolAc, out uint? aFreqCapAc, out uint? aFreqCapDc);

        string refName = "Nenhum plano de referência selecionado";
        bool hasRef = referenceSchemeGuid.HasValue && referenceSchemeGuid.Value != Guid.Empty;
        PowerProfileValues rVals = aVals;
        bool rSupEpp = false, rSupPark = false;
        uint? rBoostAc = null, rBoostDc = null, rPolAc = null, rFreqCapAc = null, rFreqCapDc = null;
        if (hasRef)
        {
            Guid rg = referenceSchemeGuid!.Value;
            refName = TryReadFriendlyName(rg, out string rn) ? rn : rg.ToString("D");
            rVals = ReadSchemeValues(rg, out _, out rSupEpp, out rSupPark);
            ReadExtendedBoostSettings(rg, out rBoostAc, out rBoostDc, out rPolAc, out rFreqCapAc, out rFreqCapDc);
        }

        string FormatBoostMode(uint? v) => v switch
        {
            0 => "0 (Desativado — impede turbo!)",
            1 => "1 (Habilitado)",
            2 => "2 (Agressivo / padrão OEM)",
            3 => "3 (Eficiente habilitado)",
            4 => "4 (Eficiente agressivo)",
            null => "Não exposto",
            _ => $"{v.Value} (OEM)"
        };

        string FormatFreqCap(uint? mhz) => mhz switch
        {
            null => "Não exposto",
            0 => "0 MHz (sem limite artificial)",
            _ => $"{mhz.Value} MHz (limite ativo!)"
        };

        var rows = new List<PowerPlanComparisonRow>
        {
            new("Estado mínimo / máximo (Na tomada)", $"{aVals.MinAcPercent}% / {aVals.MaxAcPercent}%", hasRef ? $"{rVals.MinAcPercent}% / {rVals.MaxAcPercent}%" : "Selecione um plano", aVals.MaxAcPercent < 100 ? "Alerta: máximo abaixo de 100% pode limitar o boost." : "Faixa máxima liberada."),
            new("Estado mínimo / máximo (Na bateria)", $"{aVals.MinDcPercent}% / {aVals.MaxDcPercent}%", hasRef ? $"{rVals.MinDcPercent}% / {rVals.MaxDcPercent}%" : "Selecione um plano", "Configuração na bateria preservada intacta."),
            new("Modo turbo de fábrica", $"Na tomada: {FormatBoostMode(aBoostAc)} | Na bateria: {FormatBoostMode(aBoostDc)}", hasRef ? $"Na tomada: {FormatBoostMode(rBoostAc)} | Na bateria: {FormatBoostMode(rBoostDc)}" : "Selecione um plano", aBoostAc == 0 ? "Atenção: o modo turbo está desativado neste plano!" : "Modo turbo permitido pelo plano."),
            new("Limite artificial de frequência", $"Na tomada: {FormatFreqCap(aFreqCapAc)} | Na bateria: {FormatFreqCap(aFreqCapDc)}", hasRef ? $"Na tomada: {FormatFreqCap(rFreqCapAc)} | Na bateria: {FormatFreqCap(rFreqCapDc)}" : "Selecione um plano", aFreqCapAc is > 0 ? "Atenção: há um limite manual de MHz restringindo o processador." : "Sem teto artificial de frequência."),
            new("Preferência de energia", aSupEpp ? $"{aVals.EppAc} (0 = mais desempenho, 100 = mais economia)" : "Não exposto neste hardware", hasRef ? (rSupEpp ? $"{rVals.EppAc}" : "Não exposto") : "Selecione um plano", "Escala nativa do Windows (inversa ao controle visual do Quick CPU)."),
            new("Política de boost da plataforma", aPolAc.HasValue ? $"{aPolAc.Value}%" : "Não exposto", hasRef ? (rPolAc.HasValue ? $"{rPolAc.Value}%" : "Não exposto") : "Selecione um plano", "Usado somente quando suportado pela plataforma."),
            new("Núcleos disponíveis (Estacionamento)", aSupPark ? $"{aVals.ParkMinAcPercent}%" : "Não exposto", hasRef ? (rSupPark ? $"{rVals.ParkMinAcPercent}%" : "Não exposto") : "Selecione um plano", "Ajustado separadamente na aba Estacionamento.")
        };

        var notes = new List<string>();
        if (aBoostAc == 0) notes.Add("O modo turbo de fábrica está DESATIVADO no plano ativo.");
        if (aFreqCapAc is > 0) notes.Add($"Existe um limite artificial de frequência ativo ({aFreqCapAc.Value} MHz).");
        if (aVals.MaxAcPercent < 100) notes.Add($"Estado máximo do processador está em {aVals.MaxAcPercent}% (abaixo de 100%).");
        if (!aSupThr) notes.Add("Controles de estado mínimo/máximo não foram expostos pelo Windows.");
        if (notes.Count == 0) notes.Add("Nenhum bloqueio de boost detectado no plano de energia ativo. O boost de fábrica depende de carga, temperatura e limites do fabricante.");

        return new PowerPlanComparisonReport(
            activeName,
            refName,
            spec,
            string.Join(" ", notes),
            rows,
            DateTimeOffset.UtcNow);
    }

    private static void ReadExtendedBoostSettings(
        Guid schemeGuid,
        out uint? boostModeAc,
        out uint? boostModeDc,
        out uint? boostPolAc,
        out uint? freqCapAc,
        out uint? freqCapDc)
    {
        Guid sub = SubgroupProcessor;
        Guid gBoost = SettingPerfBoostMode;
        Guid gPol = SettingPerfBoostPol;
        Guid gFreq = SettingProcFreqMax;

        boostModeAc = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref gBoost, out uint bAc) == ErrorSuccess ? bAc : null;
        boostModeDc = PowerReadDCValueIndex(nint.Zero, ref schemeGuid, ref sub, ref gBoost, out uint bDc) == ErrorSuccess ? bDc : null;
        boostPolAc = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref gPol, out uint pAc) == ErrorSuccess ? pAc : null;
        freqCapAc = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref gFreq, out uint fAc) == ErrorSuccess ? fAc : null;
        freqCapDc = PowerReadDCValueIndex(nint.Zero, ref schemeGuid, ref sub, ref gFreq, out uint fDc) == ErrorSuccess ? fDc : null;
    }

    public CpuBoostCapabilityReport InspectCapabilities()
    {
        bool onAc = false;
        bool hasBattery = false;
        if (GetSystemPowerStatus(out var pwr))
        {
            hasBattery = pwr.BatteryFlag != 128 && pwr.BatteryFlag != 255;
            // P2-2 fix: ACLineStatus==255 (Unknown) is only treated as AC when no battery is present
            onAc = pwr.ACLineStatus == 1 || (pwr.ACLineStatus == 255 && !hasBattery);
        }

        Guid activeGuid = ReadActiveSchemeGuid() ?? GuidBalancedScheme;
        string activeName = TryReadFriendlyName(activeGuid, out string nm) ? nm : activeGuid.ToString("D");
        var current = ReadSchemeValues(activeGuid, out bool supThrottle, out bool supEpp, out bool supPark, out bool supBoost, out bool supFreqCap);

        var (managedGuid, _, oemBaseline) = ResolveManagedCloneAndOemBaseline(activeGuid, current);
        int wheaCount = CountRecentWheaErrors(TimeSpan.FromHours(24), out bool wheaProbeOk);
        bool wheaHealthy = wheaProbeOk && wheaCount == 0;
        bool policyLocked = IsPowerPolicyManagedByGpo();

        // B06 HARD FIX: SensorHealthy strictly requires REAL, FRESH, SAFE thermal telemetry (NEVER conflated with WHEA or min/max support!)
        var nowUtc = DateTimeOffset.UtcNow;
        var thermal = _thermalProvider is not null ? _thermalProvider() : ThermalTelemetryReading.Unavailable();
        bool thermalHealthy = thermal.IsFreshAndSafe(nowUtc);
        string thermalLabel = thermalHealthy
            ? $"{thermal.Celsius!.Value:F1} °C ({thermal.Source})"
            : thermal.Available && thermal.Celsius.HasValue
                ? $"Bloqueado ({thermal.Celsius.Value:F1} °C ou leitura expirada • {thermal.Source})"
                : $"N/D ({thermal.Source})";

        string summary = policyLocked
            ? "Política corporativa/MDM gerencia planos de energia; alteração bloqueada."
            : !onAc
                ? "Executando em bateria (DC): presets de desempenho CA bloqueados; bateria preservada."
                : !wheaHealthy
                    ? (!wheaProbeOk
                        ? "Telemetria WHEA indisponível (fail-closed): somente modo Equilibrado/OEM disponível."
                        : $"Detectados {wheaCount} evento(s) WHEA nas últimas 24h: presets agressivos bloqueados; Equilibrado/OEM disponível.")
                    : !thermalHealthy
                        ? $"Sensor térmico real indisponível ou fora da janela ({thermalLabel}): preset agressivo (Máximo CA) bloqueado por segurança (B06); modo Equilibrado/Adaptativo OEM disponível."
                        : $"PowrProf nativo pronto ({activeName}) • Térmico={thermalLabel}, WHEA=0, BoostMode={(supBoost ? "Sim" : "N/D")}, FreqCap={(supFreqCap ? "Sim" : "N/D")}.";

        return new CpuBoostCapabilityReport(
            onAc,
            hasBattery,
            activeGuid,
            activeName,
            managedGuid,
            managedGuid.HasValue ? "Clone gerenciado único IGNITE" : activeName,
            current,
            oemBaseline,
            supThrottle,
            supEpp,
            supPark,
            !wheaHealthy,
            wheaCount,
            SensorHealthy: thermalHealthy,
            policyLocked,
            summary,
            nowUtc,
            SupportsBoostMode: supBoost,
            SupportsFreqCap: supFreqCap,
            WheaHealthy: wheaHealthy,
            ThermalTelemetryHealthy: thermalHealthy,
            ThermalSourceLabel: thermalLabel,
            ObservedThermalCelsius: thermal.Celsius);
    }

    public CpuBoostPreview BuildPreview(CpuBoostPresetKind preset, CpuBoostCapabilityReport? report = null)
    {
        var cap = report ?? InspectCapabilities();
        string title = preset switch
        {
            CpuBoostPresetKind.BalancedOem => "Equilibrado / OEM (padrão de fábrica)",
            CpuBoostPresetKind.AdaptiveAc => "Desempenho adaptativo na tomada (mantém turbo de fábrica)",
            CpuBoostPresetKind.FactoryBoostAc => "Restaurar boost de fábrica (PERFBOOSTMODE / limite MHz OEM)",
            CpuBoostPresetKind.MaximumAc => "Máximo desempenho na tomada (exige sensor térmico real)",
            _ => "Desconhecido"
        };

        string modeKey = preset switch
        {
            CpuBoostPresetKind.BalancedOem => "balanced",
            CpuBoostPresetKind.AdaptiveAc => "adaptive",
            CpuBoostPresetKind.FactoryBoostAc => "factory_boost",
            CpuBoostPresetKind.MaximumAc => "maximum",
            _ => "invalid"
        };

        // B06 & P2-4 HARD FIX:
        // - BalancedOem: always allowed as safe recovery path (unless GPO locked).
        // - FactoryBoostAc: requires at least one controllable factory boost knob (PERFBOOSTMODE/PROCFREQMAX or MaxAc<100).
        // - MaximumAc (aggressive): STRICTLY requires ThermalTelemetryHealthy == true && WheaHealthy == true && AC!
        bool isRecoveryPreset = preset == CpuBoostPresetKind.BalancedOem;
        bool isAggressivePreset = preset == CpuBoostPresetKind.MaximumAc;
        bool factoryKnobAvailable = preset != CpuBoostPresetKind.FactoryBoostAc
            || cap.SupportsBoostMode || cap.SupportsFreqCap || cap.CurrentValues.MaxAcPercent < 100;
        bool thermalGateOk = !isAggressivePreset || cap.ThermalTelemetryHealthy;
        bool eligible = !cap.ManagedByPolicy && cap.SupportsThrottleMinMax && factoryKnobAvailable
            && (isRecoveryPreset || (cap.IsOnAcPower && cap.WheaHealthy && thermalGateOk));

        var proposed = Ignite55Contracts.ComposePowerProfile(
            oem: cap.OemBaselineValues,
            existingManaged: cap.CurrentValues,
            energyMode: modeKey,
            parkingMinAc: null,
            onAcPower: isRecoveryPreset || cap.IsOnAcPower,
            capabilityVerified: cap.SupportsThrottleMinMax,
            consent: true,
            homologated: true,
            sensorHealthy: isRecoveryPreset || (cap.WheaHealthy && thermalGateOk),
            conflictActive: cap.ManagedByPolicy);

        string reason = eligible && proposed is not null
            ? $"Elegível via Win32 PowrProf (clone único preservando OEM, DC e estacionamento separado; térmico: {cap.ThermalSourceLabel})."
            : cap.ManagedByPolicy
                ? "Bloqueado por política corporativa/GPO de energia."
                : !cap.IsOnAcPower && !isRecoveryPreset
                    ? "Bloqueado na bateria (DC): conecte à tomada (CA) para presets de desempenho."
                    : !cap.WheaHealthy && !isRecoveryPreset
                        ? $"Bloqueado por segurança WHEA: {cap.RecentWheaCount} evento(s) ou leitura indisponível."
                        : isAggressivePreset && !cap.ThermalTelemetryHealthy
                            ? $"Preset agressivo bloqueado (B06): sensor térmico real confiável não disponível ({cap.ThermalSourceLabel}). Use Equilibrado/OEM ou Adaptativo."
                            : "Capacidade PowrProf indisponível neste dispositivo.";

        var p = proposed ?? cap.CurrentValues;
        var items = new List<CpuBoostPreviewItem>
        {
            new("Estado mínimo do processador (Na tomada)", $"{cap.CurrentValues.MinAcPercent}%", $"{p.MinAcPercent}%", cap.SupportsThrottleMinMax ? "Suportado" : "Indisponível"),
            new("Estado máximo do processador (Na tomada)", $"{cap.CurrentValues.MaxAcPercent}%", $"{p.MaxAcPercent}%", cap.SupportsThrottleMinMax ? "Suportado" : "Indisponível"),
            new("Modo turbo de fábrica (PERFBOOSTMODE)", $"{cap.CurrentValues.BoostModeAc}", $"{p.BoostModeAc}", cap.SupportsBoostMode ? "Suportado (OEM)" : "Não exposto"),
            new("Limite artificial de frequência (PROCFREQMAX)", cap.CurrentValues.FreqMaxCapMhzAc == 0 ? "0 MHz (sem limite)" : $"{cap.CurrentValues.FreqMaxCapMhzAc} MHz", p.FreqMaxCapMhzAc == 0 ? "0 MHz (sem limite)" : $"{p.FreqMaxCapMhzAc} MHz", cap.SupportsFreqCap ? "Suportado" : "Não exposto"),
            new("Preferência de energia (EPP)", cap.SupportsEpp ? $"{cap.CurrentValues.EppAc}" : "N/D", cap.SupportsEpp ? $"{p.EppAc}" : "N/D", cap.SupportsEpp ? "Suportado" : "Não exposto neste hardware"),
            new("Validação térmica real (B06) / WHEA / Bateria", $"Térmico={cap.ThermalSourceLabel} | WHEA={(cap.WheaHealthy ? "OK (0)" : "Alerta")} | DC={cap.CurrentValues.MinDcPercent}-{cap.CurrentValues.MaxDcPercent}%", "Bateria e OEM preservados", isAggressivePreset ? (cap.ThermalTelemetryHealthy ? "Térmico OK" : "Bloqueado (sem sensor térmico)") : "Verificado")
        };

        return new CpuBoostPreview(
            preset,
            title,
            eligible && proposed is not null,
            reason,
            items,
            "Boost por política de energia; não altera multiplicador, tensão ou firmware. Sem Ryzen Master ou driver externo.",
            "Snapshot salvo antes da alteração; restauração Compare-and-Swap reverte ao plano e índices anteriores se não houver drift externo.");
    }

    public CpuBoostOperationResult ApplyPreset(CpuBoostPresetKind preset, bool explicitConsent, bool hasActiveConflict = false)
    {
        if (!explicitConsent)
            return new CpuBoostOperationResult(false, ActionLifecycleState.Blocked, null, null, "Consentimento explícito obrigatório antes de aplicar preset de CPU Boost.");

        if (hasActiveConflict)
            return new CpuBoostOperationResult(false, ActionLifecycleState.Blocked, null, null, "Conflito ativo (otimizador externo ou manutenção pesada) impede escrita de plano de energia.");

        var cap = InspectCapabilities();
        var preview = BuildPreview(preset, cap);
        if (!preview.IsEligible)
            return new CpuBoostOperationResult(false, ActionLifecycleState.Blocked, cap.ActiveSchemeGuid, cap.CurrentValues, preview.EligibilityReason);

        string modeKey = preset switch
        {
            CpuBoostPresetKind.BalancedOem => "balanced",
            CpuBoostPresetKind.AdaptiveAc => "adaptive",
            CpuBoostPresetKind.FactoryBoostAc => "factory_boost",
            CpuBoostPresetKind.MaximumAc => "maximum",
            _ => "balanced"
        };
        string actionId = preset switch
        {
            CpuBoostPresetKind.BalancedOem => "power.profile.balanced",
            CpuBoostPresetKind.AdaptiveAc => "power.profile.adaptive",
            CpuBoostPresetKind.FactoryBoostAc => "power.profile.boost.factory",
            _ => "power.profile.maximum"
        };

        bool isRecovery = preset == CpuBoostPresetKind.BalancedOem;
        bool isAggressive = preset == CpuBoostPresetKind.MaximumAc;
        bool sensorGate = isRecovery || (cap.WheaHealthy && (!isAggressive || cap.ThermalTelemetryHealthy));

        var composed = Ignite55Contracts.ComposePowerProfile(
            oem: cap.OemBaselineValues,
            existingManaged: cap.CurrentValues,
            energyMode: modeKey,
            parkingMinAc: null,
            onAcPower: isRecovery || cap.IsOnAcPower,
            capabilityVerified: cap.SupportsThrottleMinMax,
            consent: true,
            homologated: true,
            sensorHealthy: sensorGate,
            conflictActive: cap.ManagedByPolicy);

        if (composed is null)
            return new CpuBoostOperationResult(false, ActionLifecycleState.Blocked, cap.ActiveSchemeGuid, cap.CurrentValues, "Composição de política de energia rejeitada pelo contrato 5.5.");

        // P0-4 fix: persist immutable original OEM baseline once before first clone creation
        EnsureImmutableOemBaselinePersisted(cap.ActiveSchemeGuid, cap.CurrentValues);

        var corr = Guid.NewGuid();
        Guid targetGuid = cap.ManagedCloneGuid ?? Guid.Empty;
        if (targetGuid == Guid.Empty)
        {
            Guid src = cap.ActiveSchemeGuid;
            if (PowerDuplicateScheme(nint.Zero, ref src, out nint dupPtr) != ErrorSuccess || dupPtr == nint.Zero)
                return new CpuBoostOperationResult(false, ActionLifecycleState.Failed, cap.ActiveSchemeGuid, cap.CurrentValues, "Falha ao criar clone gerenciado único via PowerDuplicateScheme.");
            try { targetGuid = Marshal.PtrToStructure<Guid>(dupPtr); }
            finally { _ = LocalFree(dupPtr); }

            byte[] nameBytes = System.Text.Encoding.Unicode.GetBytes("IGNITE Managed Power Plan\0");
            _ = PowerWriteFriendlyName(nint.Zero, ref targetGuid, nint.Zero, nint.Zero, nameBytes, (uint)nameBytes.Length);
        }

        string beforePayload = SerializeState(cap.ActiveSchemeGuid, cap.CurrentValues);
        string plannedPayload = SerializeState(targetGuid, composed);

        var snap = RecoverySnapshot.Create(
            corr, actionId, BoostLedgerScope, Environment.UserName, "5.5.0",
            existedBefore: true, valueType: "PowerSchemeValues",
            previousValue: beforePayload, appliedValue: plannedPayload, RollbackKind.CompareAndSwap);
        _journal.SaveSnapshot(snap);
        _journal.AppendJournal(corr, actionId, OperationState.Applying, snap.SnapshotId, $"Aplicando {preview.PresetTitle} no clone {targetGuid:D}");

        var prevTargetVals = ReadSchemeValues(targetGuid, out _, out _, out _, out _, out _);
        if (!WriteAcIndicesAndActivate(targetGuid, composed, cap.SupportsEpp, cap.SupportsBoostMode, cap.SupportsFreqCap, out string writeErr))
        {
            // P2-2 fix: compensate indices and active scheme on partial write failure
            _ = WriteAcIndicesAndActivate(targetGuid, prevTargetVals, cap.SupportsEpp, cap.SupportsBoostMode, cap.SupportsFreqCap, out _);
            Guid prev = cap.ActiveSchemeGuid;
            _ = PowerSetActiveScheme(nint.Zero, ref prev);
            _journal.AppendJournal(corr, actionId, OperationState.Failed, snap.SnapshotId, $"{writeErr}; plano anterior restaurado.");
            return new CpuBoostOperationResult(false, ActionLifecycleState.Failed, prev, cap.CurrentValues, $"{writeErr}; plano anterior preservado.", snap.SnapshotId);
        }

        // B05 fix: independent readback verifying Min/Max/EPP/BoostMode/FreqCap + DC preservation
        Guid observedGuid = ReadActiveSchemeGuid() ?? Guid.Empty;
        var observedValues = ReadSchemeValues(observedGuid, out _, out _, out _, out _, out _);
        bool verified = observedGuid == targetGuid
            && observedValues.MinAcPercent == composed.MinAcPercent
            && observedValues.MaxAcPercent == composed.MaxAcPercent
            && (!cap.SupportsEpp || observedValues.EppAc == composed.EppAc)
            && (!cap.SupportsBoostMode || observedValues.BoostModeAc == composed.BoostModeAc)
            && (!cap.SupportsFreqCap || observedValues.FreqMaxCapMhzAc == composed.FreqMaxCapMhzAc)
            && observedValues.MinDcPercent == composed.MinDcPercent
            && observedValues.MaxDcPercent == composed.MaxDcPercent;

        var finalState = verified ? ActionLifecycleState.Verified : ActionLifecycleState.Failed;
        _journal.AppendJournal(corr, actionId, verified ? OperationState.Verified : OperationState.Failed, snap.SnapshotId,
            $"Readback PowrProf: GUID={observedGuid:D} Min={observedValues.MinAcPercent}% Max={observedValues.MaxAcPercent}% EPP={observedValues.EppAc}");

        var ledger = ActionLedgerEntry.Create(
            actionId: actionId, scope: BoostLedgerScope, targetKey: targetGuid.ToString("D"),
            userSid: Environment.UserName, hardwareFingerprint: Environment.MachineName,
            capabilityState: "Verified", planHash: snap.IntegritySha256, consentUtc: DateTimeOffset.UtcNow,
            beforeValue: beforePayload, afterValue: SerializeState(observedGuid, observedValues),
            durability: ActionDurability.PersistedNative, lifecycleState: finalState,
            owner: "IGNITE", lastKnownGood: beforePayload, failureCount: verified ? 0 : 1, snapshotId: snap.SnapshotId);
        _journal.UpsertLedgerEntry(ledger);

        return new CpuBoostOperationResult(
            verified, finalState, observedGuid, observedValues,
            verified
                ? $"Preset '{preview.PresetTitle}' aplicado e verificado por readback (Min={observedValues.MinAcPercent}%, Max={observedValues.MaxAcPercent}%, EPP={observedValues.EppAc}; DC e OEM preservados)."
                : $"Preset aplicado parcialmente (readback divergiu: Min={observedValues.MinAcPercent}%, Max={observedValues.MaxAcPercent}%).",
            snap.SnapshotId);
    }

    public CpuBoostOperationResult RestorePreviousCas(bool explicitConsent)
    {
        if (!explicitConsent)
            return new CpuBoostOperationResult(false, ActionLifecycleState.Blocked, null, null, "Confirmação explícita necessária para restaurar plano anterior.");

        var latest = _journal.GetLedgerEntries(200)
            .FirstOrDefault(e => e.Scope == BoostLedgerScope && e.VerifyIntegrity() && !string.IsNullOrWhiteSpace(e.BeforeValue));
        // P1-R1 fix: NEVER execute a second restore after RolledBack (protects OEM power scheme from ever being mutated!)
        if (latest is not null && latest.LifecycleState == ActionLifecycleState.RolledBack)
        {
            return new CpuBoostOperationResult(false, ActionLifecycleState.Blocked, ReadActiveSchemeGuid(), null,
                "O plano de energia anterior já foi restaurado via CAS; nenhuma alteração pendente.");
        }
        if (latest is null || latest.LifecycleState != ActionLifecycleState.Verified
            || !TryDeserializeState(latest.BeforeValue, out Guid prevGuid, out var prevVals)
            || !TryDeserializeState(latest.AfterValue, out Guid appliedGuid, out var appliedVals))
        {
            return new CpuBoostOperationResult(false, ActionLifecycleState.Blocked, null, null,
                "Nenhum snapshot íntegro e verificado de CPU Boost encontrado para restauração Compare-and-Swap.");
        }

        Guid currentGuid = ReadActiveSchemeGuid() ?? Guid.Empty;
        var currentVals = ReadSchemeValues(currentGuid, out _, out bool supEpp, out _, out bool supBoost, out bool supFreqCap);

        if (currentGuid != appliedGuid || Ignite55Contracts.RestorePowerCas(currentVals, appliedVals, prevVals) is null)
        {
            return new CpuBoostOperationResult(false, ActionLifecycleState.Drifted, currentGuid, currentVals,
                "Alteração externa detectada no plano de energia atual; restauração CAS bloqueada para não sobrescrever sua configuração atual.");
        }

        // P0-4 & B05 fix: if reverting inside the same clone GUID, write prevVals (incl. BoostMode & FreqCap) back; otherwise switch back to OEM GUID
        bool restoredWriteOk;
        if (prevGuid == currentGuid)
        {
            restoredWriteOk = WriteAcIndicesAndActivate(prevGuid, prevVals, supEpp, supBoost, supFreqCap, out _);
        }
        else
        {
            restoredWriteOk = PowerSetActiveScheme(nint.Zero, ref prevGuid) == ErrorSuccess;
        }

        if (!restoredWriteOk)
            return new CpuBoostOperationResult(false, ActionLifecycleState.Failed, currentGuid, currentVals, $"Falha ao restaurar plano anterior {prevGuid:D}.");

        Guid readbackGuid = ReadActiveSchemeGuid() ?? Guid.Empty;
        var readbackVals = ReadSchemeValues(readbackGuid, out _, out _, out _, out _, out _);
        bool ok = readbackGuid == prevGuid
            && readbackVals.MinAcPercent == prevVals.MinAcPercent
            && readbackVals.MaxAcPercent == prevVals.MaxAcPercent
            && (!supEpp || readbackVals.EppAc == prevVals.EppAc)
            && (!supBoost || readbackVals.BoostModeAc == prevVals.BoostModeAc)
            && (!supFreqCap || readbackVals.FreqMaxCapMhzAc == prevVals.FreqMaxCapMhzAc);

        _journal.AppendJournal(Guid.NewGuid(), "power.profile.restore", ok ? OperationState.RolledBack : OperationState.Failed, latest.SnapshotId,
            ok ? $"Plano anterior {prevGuid:D} restaurado e verificado via CAS." : $"Readback de restauração divergiu (atual={readbackGuid:D}).");
        if (ok)
        {
            // P2-4 fix: mark ledger entry RolledBack so subsequent restore does not report false Drifted!
            _journal.UpsertLedgerEntry(ActionLedgerEntry.Create(
                actionId: latest.ActionId, scope: BoostLedgerScope, targetKey: latest.TargetKey,
                userSid: latest.UserSid, hardwareFingerprint: latest.HardwareFingerprint,
                capabilityState: latest.CapabilityState, planHash: latest.PlanHash,
                consentUtc: latest.ConsentUtc,
                beforeValue: latest.BeforeValue, afterValue: SerializeState(readbackGuid, readbackVals),
                durability: ActionDurability.PersistedNative, lifecycleState: ActionLifecycleState.RolledBack,
                owner: "IGNITE", lastKnownGood: latest.BeforeValue, failureCount: 0, snapshotId: latest.SnapshotId));
        }

        string prevName = TryReadFriendlyName(prevGuid, out string n) ? n : prevGuid.ToString("D");
        return new CpuBoostOperationResult(
            ok,
            ok ? ActionLifecycleState.RolledBack : ActionLifecycleState.Failed,
            readbackGuid,
            readbackVals,
            ok ? $"Plano anterior ({prevName}: Min={readbackVals.MinAcPercent}%, Max={readbackVals.MaxAcPercent}%) restaurado e verificado via CAS."
               : "Falha na verificação de valores após restaurar plano anterior.");
    }

    private void EnsureImmutableOemBaselinePersisted(Guid activeGuid, PowerProfileValues current)
    {
        var existing = _journal.GetLedgerEntries(200)
            .FirstOrDefault(e => e.Scope == OemBaselineScope && e.VerifyIntegrity());
        if (existing is not null) return;

        string serialized = SerializeState(activeGuid, current);
        var entry = ActionLedgerEntry.Create(
            actionId: "power.oem.baseline", scope: OemBaselineScope, targetKey: "oem_original",
            userSid: Environment.UserName, hardwareFingerprint: Environment.MachineName,
            capabilityState: "Baseline", planHash: "IMMUTABLE", consentUtc: DateTimeOffset.UtcNow,
            beforeValue: serialized, afterValue: serialized,
            durability: ActionDurability.PersistedNative, lifecycleState: ActionLifecycleState.Verified,
            owner: "IGNITE", lastKnownGood: serialized, failureCount: 0, snapshotId: null);
        _journal.UpsertLedgerEntry(entry);
    }

    private (Guid? ManagedGuid, Guid OemGuid, PowerProfileValues OemBaseline) ResolveManagedCloneAndOemBaseline(Guid activeGuid, PowerProfileValues current)
    {
        var entries = _journal.GetLedgerEntries(200);
        Guid oemGuid = activeGuid;
        PowerProfileValues oemVals = current;

        var oemEntry = entries.FirstOrDefault(e => e.Scope == OemBaselineScope && e.VerifyIntegrity());
        if (oemEntry is not null && TryDeserializeState(oemEntry.BeforeValue, out Guid savedOemGuid, out var savedOemVals))
        {
            oemGuid = savedOemGuid;
            oemVals = savedOemVals;
        }

        // P0-4 fix: verify clone ACTUALLY exists via TryReadFriendlyName Win32 return code (not non-empty GUID string!)
        var boostEntry = entries.FirstOrDefault(e => e.Scope == BoostLedgerScope && e.VerifyIntegrity());
        if (boostEntry is not null && Guid.TryParse(boostEntry.TargetKey, out Guid cloneGuid) && TryReadFriendlyName(cloneGuid, out _))
        {
            return (cloneGuid, oemGuid, oemVals);
        }

        if (TryReadFriendlyName(activeGuid, out string activeName) && activeName.Contains("IGNITE", StringComparison.OrdinalIgnoreCase))
            return (activeGuid, oemGuid, oemVals);

        return (null, oemGuid, oemVals);
    }

    private static bool WriteAcIndicesAndActivate(
        Guid targetGuid,
        PowerProfileValues values,
        bool supportsEpp,
        bool supportsBoostMode,
        bool supportsFreqCap,
        out string error)
    {
        Guid sub = SubgroupProcessor;
        Guid minG = SettingProcThrottleMin;
        Guid maxG = SettingProcThrottleMax;
        Guid eppG = SettingPerfEpp;
        Guid boostG = SettingPerfBoostMode;
        Guid freqG = SettingProcFreqMax;

        uint rc1 = PowerWriteACValueIndex(nint.Zero, ref targetGuid, ref sub, ref minG, (uint)values.MinAcPercent);
        uint rc2 = PowerWriteACValueIndex(nint.Zero, ref targetGuid, ref sub, ref maxG, (uint)values.MaxAcPercent);
        uint rc3 = supportsEpp ? PowerWriteACValueIndex(nint.Zero, ref targetGuid, ref sub, ref eppG, (uint)values.EppAc) : ErrorSuccess;
        // B05 fix: write documented PERFBOOSTMODE and PROCFREQMAX when supported by OEM/platform (never fixed GHz/MSR/voltage!)
        uint rc4 = supportsBoostMode ? PowerWriteACValueIndex(nint.Zero, ref targetGuid, ref sub, ref boostG, (uint)Math.Clamp(values.BoostModeAc, 0, 6)) : ErrorSuccess;
        uint rc5 = supportsFreqCap ? PowerWriteACValueIndex(nint.Zero, ref targetGuid, ref sub, ref freqG, (uint)Math.Max(0, values.FreqMaxCapMhzAc)) : ErrorSuccess;
        uint rcAct = PowerSetActiveScheme(nint.Zero, ref targetGuid);

        if (rc1 != ErrorSuccess || rc2 != ErrorSuccess || rc3 != ErrorSuccess || rc4 != ErrorSuccess || rc5 != ErrorSuccess || rcAct != ErrorSuccess)
        {
            error = $"Falha PowrProf (rc={rc1}/{rc2}/{rc3}/{rc4}/{rc5}/{rcAct})";
            return false;
        }
        error = "";
        return true;
    }

    private static Guid? ReadActiveSchemeGuid()
    {
        if (PowerGetActiveScheme(nint.Zero, out nint ptr) != ErrorSuccess || ptr == nint.Zero)
            return null;
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { _ = LocalFree(ptr); }
    }

    private static bool TryReadFriendlyName(Guid schemeGuid, out string name)
    {
        name = "";
        uint size = 0;
        uint rc = PowerReadFriendlyName(nint.Zero, ref schemeGuid, nint.Zero, nint.Zero, null, ref size);
        // ERROR_MORE_DATA (234) or ERROR_SUCCESS with valid size
        if ((rc != ErrorSuccess && rc != 234) || size == 0 || size > 4096)
            return false;
        byte[] buf = new byte[size];
        if (PowerReadFriendlyName(nint.Zero, ref schemeGuid, nint.Zero, nint.Zero, buf, ref size) != ErrorSuccess)
            return false;
        name = System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0');
        return !string.IsNullOrWhiteSpace(name);
    }

    private static PowerProfileValues ReadSchemeValues(Guid schemeGuid, out bool supThrottle, out bool supEpp, out bool supPark) =>
        ReadSchemeValues(schemeGuid, out supThrottle, out supEpp, out supPark, out _, out _);

    private static PowerProfileValues ReadSchemeValues(
        Guid schemeGuid,
        out bool supThrottle,
        out bool supEpp,
        out bool supPark,
        out bool supBoost,
        out bool supFreqCap)
    {
        Guid sub = SubgroupProcessor;
        Guid minG = SettingProcThrottleMin;
        Guid maxG = SettingProcThrottleMax;
        Guid eppG = SettingPerfEpp;
        Guid boostG = SettingPerfBoostMode;
        Guid freqG = SettingProcFreqMax;
        Guid parkG = SettingCoreParkMinCores;

        bool okMinAc = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref minG, out uint minAc) == ErrorSuccess;
        bool okMaxAc = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref maxG, out uint maxAc) == ErrorSuccess;
        bool okEpp = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref eppG, out uint eppAc) == ErrorSuccess;
        bool okPark = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref parkG, out uint parkAc) == ErrorSuccess;
        bool okBoost = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref boostG, out uint boostAc) == ErrorSuccess;
        bool okFreq = PowerReadACValueIndex(nint.Zero, ref schemeGuid, ref sub, ref freqG, out uint freqCapAc) == ErrorSuccess;
        bool okMinDc = PowerReadDCValueIndex(nint.Zero, ref schemeGuid, ref sub, ref minG, out uint minDc) == ErrorSuccess;
        bool okMaxDc = PowerReadDCValueIndex(nint.Zero, ref schemeGuid, ref sub, ref maxG, out uint maxDc) == ErrorSuccess;

        supThrottle = okMinAc && okMaxAc;
        supEpp = okEpp;
        supPark = okPark;
        supBoost = okBoost;
        supFreqCap = okFreq;

        return new PowerProfileValues(
            MinAcPercent: okMinAc ? (int)Math.Clamp(minAc, 0, 100) : 5,
            MaxAcPercent: okMaxAc ? (int)Math.Clamp(maxAc, 0, 100) : 100,
            EppAc: okEpp ? (int)Math.Clamp(eppAc, 0, 100) : 50,
            ParkMinAcPercent: okPark ? (int)Math.Clamp(parkAc, 0, 100) : 100,
            MinDcPercent: okMinDc ? (int)Math.Clamp(minDc, 0, 100) : 5,
            MaxDcPercent: okMaxDc ? (int)Math.Clamp(maxDc, 0, 100) : 100,
            BoostModeAc: okBoost ? (int)boostAc : 2,
            FreqMaxCapMhzAc: okFreq ? (int)freqCapAc : 0);
    }

    private static int CountRecentWheaErrors(TimeSpan lookback, out bool probeSucceeded)
    {
        try
        {
            long ms = (long)lookback.TotalMilliseconds;
            string xpath = $"*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= {ms}]]]";
            var query = new EventLogQuery("System", PathType.LogName, xpath);
            using var reader = new EventLogReader(query);
            int count = 0;
            while (count < 20 && reader.ReadEvent() is { } ev)
            {
                ev.Dispose();
                count++;
            }
            probeSucceeded = true;
            return count;
        }
        catch
        {
            probeSucceeded = false; // P2-2 fix: fail closed when WHEA log cannot be queried
            return 0;
        }
    }

    private static bool IsPowerPolicyManagedByGpo()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Power\PowerSettings");
            if (k is null) return false;
            return k.GetValue("ActivePowerScheme") is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return true; }
    }

    private static string SerializeState(Guid schemeGuid, PowerProfileValues v) =>
        $"{schemeGuid:D}|{v.MinAcPercent}|{v.MaxAcPercent}|{v.EppAc}|{v.ParkMinAcPercent}|{v.MinDcPercent}|{v.MaxDcPercent}|{v.BoostModeAc}|{v.FreqMaxCapMhzAc}";

    private static bool TryDeserializeState(string? raw, out Guid schemeGuid, out PowerProfileValues values)
    {
        schemeGuid = Guid.Empty;
        values = new PowerProfileValues(5, 100, 50, 100, 5, 100, 2, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string[] parts = raw.Split('|');
        if (parts.Length < 8 || !Guid.TryParse(parts[0], out schemeGuid)) return false;
        if (!int.TryParse(parts[1], out int minAc) || !int.TryParse(parts[2], out int maxAc)
            || !int.TryParse(parts[3], out int eppAc) || !int.TryParse(parts[4], out int parkAc)
            || !int.TryParse(parts[5], out int minDc) || !int.TryParse(parts[6], out int maxDc)
            || !int.TryParse(parts[7], out int boostAc))
            return false;

        int freqCapAc = 0;
        if (parts.Length >= 9 && !int.TryParse(parts[8], out freqCapAc))
            return false;
        values = new PowerProfileValues(minAc, maxAc, eppAc, parkAc, minDc, maxDc, boostAc, freqCapAc);
        return true;
    }
}
