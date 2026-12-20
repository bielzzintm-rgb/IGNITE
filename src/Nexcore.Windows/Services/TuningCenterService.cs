using Nexcore.Core.Contracts;
using Nexcore.Hardware.Native;
using Nexcore.Hardware.Providers;

namespace Nexcore.Windows.Services;

public sealed record TuningCenterSnapshot(
    string CpuModel,
    string CpuVendor,
    string PrimaryGpuModel,
    string PrimaryGpuVendor,
    string PolicyStatement,
    IReadOnlyList<string> SafetyBoundaries,
    VendorGpuProbeResult? GpuProbe = null,
    bool CpuHardwareTuningBlocked = true,
    string CpuHardwareTuningStatus = "Boost por política de energia (PowrProf nativo); overclock/undervolt físico de CPU bloqueado (zero MSR/SMU/driver de kernel).",
    bool GpuAutoTuningApproved = false,
    string GpuAutoTuningStatus = "Candidato R2 bloqueado até homologação física por SKU + driver (tuning_policy.json).");

public sealed record GpuTuningGateOutcome(
    bool Allowed,
    ActionLifecycleState State,
    string Operation,
    string Summary);

/// <summary>
/// IGNITE 5.5 Boost &amp; Tuning Center (F20, docs/11_CPU_BOOST_NATIVO.md, AC51, AC89-AC90, AC177-AC185, AC210).
/// - All legacy external tool handoff/download links (Ryzen Master / Intel XTU / Adrenalin / NVIDIA App) are REMOVED.
/// - CPU Boost operates natively via PowrProf (NativeCpuBoostService); physical CPU OC/UV stays STRICTLY BLOCKED.
/// - Probes official user-mode GPU runtime capabilities (AMD Overdrive 8 / NVML / IGCL) read-only.
/// - Gates any future official GPU preset strictly behind Ignite40Contracts.IsGpuTuningAllowed (R2 fail-closed).
/// </summary>
public sealed class TuningCenterService
{
    public TuningCenterSnapshot InspectPlatform(
        SystemInventorySnapshot inventory,
        IReadOnlyList<GpuAdapterInfo> gpus,
        VendorGpuProbeResult? gpuProbe = null,
        TuningPolicyConfig? policy = null)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(gpus);

        string cpuVendor = DetectVendor(inventory.CpuName);
        var primaryGpu = gpus.Count > 0 ? gpus[0] : null;
        string gpuModel = primaryGpu?.Name ?? "N/D";
        string gpuVendor = DetectVendor(gpuModel);
        var effectivePolicy = policy ?? TuningPolicyConfig.DefaultFailClosed;

        var capCheck = new GpuTuningCapabilityEvidence(
            Operation: "official_gpu_auto",
            OfficialSdk: gpuProbe?.SupportsOfficialTuningApi == true,
            SupportedGpu: primaryGpu is not null,
            LimitsRead: gpuProbe?.SupportsReadOnlySensors == true,
            ThermalSensor: primaryGpu?.TemperatureCelsius.HasValidValue == true,
            RollbackVerified: false,
            HomologatedHardware: false);

        bool gpuAllowed = Ignite40Contracts.IsGpuTuningAllowed(effectivePolicy, capCheck);
        string gpuGateMsg = gpuAllowed
            ? "Operação oficial de GPU homologada para este SKU/driver (R2 com confirmação individual)."
            : gpuProbe?.SupportsOfficialTuningApi == true
                ? $"Runtime oficial '{gpuProbe.RuntimeLibraryName}' detectado em modo somente leitura; escrita R2 aguarda homologação física por SKU (approved_operations vazio)."
                : "API oficial de tuning de GPU não disponível para escrita neste adaptador; modo somente leitura ativo.";

        var boundaries = new[]
        {
            "CPU Boost nativo via Win32 PowrProf (Equilibrado / Adaptativo CA / Máximo CA) — sem aplicativos externos e sem redirecionamento.",
            "CPU Overclock / Undervolt físico: BLOQUEADO (não altera multiplicador, tensão, MSR, SMU ou firmware; zero driver de kernel).",
            "GPU Tuning integrado (ADLX/IGCL): candidato R2 condicionado a SDK oficial, leitura de limites, sensor térmico, rollback verificado e homologação física.",
            "Nunca aplicado no boot/logon, nunca incluído no botão 'Otimizar agora' e nunca sobrepõe limites térmicos/elétricos OEM.",
            "Sensores indisponíveis permanecem marcados como N/D sem estimativa inventada."
        };

        return new TuningCenterSnapshot(
            inventory.CpuName,
            cpuVendor,
            gpuModel,
            gpuVendor,
            "Boost e Tuning 5.5 — Boost nativo via PowrProf; sem redirecionamento para aplicativos externos; GPU monitorada em user-mode com gate R2 fail-closed.",
            boundaries,
            gpuProbe,
            CpuHardwareTuningBlocked: true,
            CpuHardwareTuningStatus: "Boost nativo via política PowrProf; escrita física de CPU (MSR/tensão/clock fixo) permanentemente bloqueada.",
            GpuAutoTuningApproved: gpuAllowed,
            GpuAutoTuningStatus: gpuGateMsg);
    }

    public static GpuTuningGateOutcome EvaluateGpuTuningRequest(
        GpuTuningCapabilityEvidence capability,
        TuningPolicyConfig? policy = null)
    {
        ArgumentNullException.ThrowIfNull(capability);
        var effectivePolicy = policy ?? TuningPolicyConfig.DefaultFailClosed;

        if (capability.Cpu)
        {
            return new GpuTuningGateOutcome(false, ActionLifecycleState.Blocked, capability.Operation,
                "Tuning físico de CPU é estritamente bloqueado pela política de segurança IGNITE 5.5.");
        }

        if (capability.OnBoot || capability.OneClick || capability.Firmware || capability.Manual)
        {
            return new GpuTuningGateOutcome(false, ActionLifecycleState.Blocked, capability.Operation,
                "Tuning de GPU nunca é permitido no boot, no fluxo rápido, em firmware ou modo manual livre.");
        }

        bool allowed = Ignite40Contracts.IsGpuTuningAllowed(effectivePolicy, capability);
        return allowed
            ? new GpuTuningGateOutcome(true, ActionLifecycleState.Available, capability.Operation,
                $"Operação oficial '{capability.Operation}' aprovada nos portões R2 de capacidade e homologação.")
            : new GpuTuningGateOutcome(false, ActionLifecycleState.Blocked, capability.Operation,
                $"Operação '{capability.Operation}' bloqueada: requer aprovação em tuning_policy.json, SDK oficial, limites, sensor térmico, rollback e homologação física.");
    }

    private static string DetectVendor(string name)
    {
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
            return "AMD";
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase) || name.Contains("Core", StringComparison.OrdinalIgnoreCase))
            return "Intel";
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || name.Contains("RTX", StringComparison.OrdinalIgnoreCase))
            return "NVIDIA";
        return "Outro";
    }
}
