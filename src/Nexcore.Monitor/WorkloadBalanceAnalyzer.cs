using System.Diagnostics;
using Nexcore.Core.Contracts;
using Nexcore.Hardware.Providers;

namespace Nexcore.Monitor;

public enum BottleneckClassification
{
    Inconclusive,
    Balanced,
    CpuContention,
    Gpu3DSaturation,
    VideoEncodeContention,
    VramPressure,
    MemoryPressure,
    MixedContention
}

public sealed record WorkloadWindowSample(
    long MonotonicMs,
    DateTimeOffset TimestampUtc,
    double? CpuUsagePercent,
    double? Gpu3DPercent,
    double? VideoEncodePercent,
    double? VramUsedGb,
    double? VramTotalGb,
    double? RamAvailableGb,
    double? HardFaultsPerSec,
    double? P99FrametimeMs,
    string? TopForegroundProcess,
    string? SecondaryWorkloadProcess);

public sealed record WorkloadDiagnosis(
    BottleneckClassification Classification,
    string Label,
    double Confidence,
    string EvidenceSummary,
    IReadOnlyList<string> Recommendations,
    int SampleCount,
    bool IsLowConfidence);

/// <summary>
/// Passive, read-only Workload Balance Engine (docs/15_WORKLOAD.md, WB01, AC30).
/// Observes synchronized CPU, GPU 3D, Video Encode, VRAM, RAM, and optional frametime without injecting into games or modifying third-party apps.
/// </summary>
public sealed class WorkloadBalanceAnalyzer
{
    private static readonly HashSet<string> KnownSecondaryWorkloads = new(StringComparer.OrdinalIgnoreCase)
    {
        "obs64", "obs32", "Streamlabs OBS", "XSplit.Core", "Discord", "chrome", "msedge", "firefox",
        "brave", "opera", "Teams", "ms-teams", "Zoom", "ffmpeg", "HandBrake", "Resolve", "Premiere"
    };

    private readonly List<WorkloadWindowSample> _samples = [];
    private readonly object _samplesLock = new();
    private readonly Stopwatch _monotonic = Stopwatch.StartNew();

    public IReadOnlyList<WorkloadWindowSample> Samples
    {
        get { lock (_samplesLock) { return _samples.ToArray(); } }
    }

    public void Clear()
    {
        lock (_samplesLock) { _samples.Clear(); }
    }

    public WorkloadWindowSample RecordSample(
        CpuMetricsSnapshot cpu,
        GpuAdapterInfo? primaryGpu,
        MemoryMetricsSnapshot memory,
        IReadOnlyList<ProcessSample> processes,
        double? p99FrametimeMs = null)
    {
        var secondary = processes
            .Where(p => KnownSecondaryWorkloads.Contains(p.Name) && ((p.CpuPercent ?? 0) >= 1.5 || p.WorkingSetMb >= 250))
            .OrderByDescending(p => p.CpuPercent ?? 0)
            .FirstOrDefault();

        var topApp = processes
            .Where(p => !p.IsProtected && p.HasMainWindow && !KnownSecondaryWorkloads.Contains(p.Name))
            .OrderByDescending(p => p.CpuPercent ?? 0)
            .FirstOrDefault();

        var sample = new WorkloadWindowSample(
            _monotonic.ElapsedMilliseconds,
            DateTimeOffset.UtcNow,
            cpu.UsagePercent.HasValidValue ? cpu.UsagePercent.Value : null,
            primaryGpu?.Utilization3DPercent.HasValidValue == true ? primaryGpu.Utilization3DPercent.Value : null,
            primaryGpu?.VideoEncodePercent.HasValidValue == true ? primaryGpu.VideoEncodePercent.Value : null,
            primaryGpu?.VramUsedGb.HasValidValue == true ? primaryGpu.VramUsedGb.Value : null,
            primaryGpu?.VramDedicatedTotalGb.HasValidValue == true ? primaryGpu.VramDedicatedTotalGb.Value : null,
            memory.AvailableGb.HasValidValue ? memory.AvailableGb.Value : null,
            memory.HardFaultsPerSec.HasValidValue ? memory.HardFaultsPerSec.Value : null,
            p99FrametimeMs,
            topApp?.Name,
            secondary?.Name);

        lock (_samplesLock)
        {
            _samples.Add(sample);
            if (_samples.Count > 600)
            {
                _samples.RemoveAt(0);
            }
        }

        return sample;
    }

    public static WorkloadDiagnosis Classify(IReadOnlyList<WorkloadWindowSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (samples.Count < 5)
        {
            return new WorkloadDiagnosis(
                BottleneckClassification.Inconclusive,
                "Inconclusivo",
                0.0,
                $"Amostra insuficiente ({samples.Count}/5 janelas). Colete dados em janelas sustentadas antes de inferir concorrência.",
                ["Execute uma captura local comparável (A: jogo sozinho vs B: jogo + carga adicional)."],
                samples.Count,
                true);
        }

        var cpuVals = samples.Where(s => s.CpuUsagePercent.HasValue).Select(s => s.CpuUsagePercent!.Value).ToList();
        var gpu3dVals = samples.Where(s => s.Gpu3DPercent.HasValue).Select(s => s.Gpu3DPercent!.Value).ToList();
        var encVals = samples.Where(s => s.VideoEncodePercent.HasValue).Select(s => s.VideoEncodePercent!.Value).ToList();
        var ramAvail = samples.Where(s => s.RamAvailableGb.HasValue).Select(s => s.RamAvailableGb!.Value).ToList();
        var hfVals = samples.Where(s => s.HardFaultsPerSec.HasValue).Select(s => s.HardFaultsPerSec!.Value).ToList();
        var vramRatios = samples
            .Where(s => s.VramUsedGb.HasValue && s.VramTotalGb.HasValue && s.VramTotalGb.Value > 0)
            .Select(s => s.VramUsedGb!.Value / s.VramTotalGb!.Value)
            .ToList();

        double cpuHighRatio = cpuVals.Count > 0 ? cpuVals.Count(v => v >= 85.0) / (double)cpuVals.Count : 0;
        double gpu3dHighRatio = gpu3dVals.Count > 0 ? gpu3dVals.Count(v => v >= 92.0) / (double)gpu3dVals.Count : 0;
        double encHighRatio = encVals.Count > 0 ? encVals.Count(v => v >= 75.0) / (double)encVals.Count : 0;
        double vramHighRatio = vramRatios.Count > 0 ? vramRatios.Count(v => v >= 0.90) / (double)vramRatios.Count : 0;
        double memPressureRatio = ramAvail.Count > 0
            ? samples.Count(s => s.RamAvailableGb is < 1.5 && (s.HardFaultsPerSec is > 15)) / (double)samples.Count
            : 0;

        var activeSignals = new List<(BottleneckClassification Kind, string Name, double Score)>();
        if (cpuHighRatio >= 0.5) activeSignals.Add((BottleneckClassification.CpuContention, "Concorrência de CPU", cpuHighRatio));
        if (encHighRatio >= 0.5) activeSignals.Add((BottleneckClassification.VideoEncodeContention, "Saturação de Video Encode", encHighRatio));
        if (vramHighRatio >= 0.5) activeSignals.Add((BottleneckClassification.VramPressure, "Pressão de VRAM", vramHighRatio));
        if (gpu3dHighRatio >= 0.6) activeSignals.Add((BottleneckClassification.Gpu3DSaturation, "Saturação GPU 3D", gpu3dHighRatio));
        if (memPressureRatio >= 0.4) activeSignals.Add((BottleneckClassification.MemoryPressure, "Pressão de Memória RAM", memPressureRatio));

        string? dominantSecondary = samples
            .Where(s => !string.IsNullOrWhiteSpace(s.SecondaryWorkloadProcess))
            .GroupBy(s => s.SecondaryWorkloadProcess!)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

        if (activeSignals.Count == 0)
        {
            bool hasCoreSensors = cpuVals.Count > 0 && ramAvail.Count > 0;
            if (!hasCoreSensors)
            {
                return new WorkloadDiagnosis(
                    BottleneckClassification.Inconclusive,
                    "Inconclusivo",
                    0.2,
                    "Sensores essenciais indisponíveis (N/D); não é possível afirmar gargalo.",
                    ["Verifique permissões de contadores do Windows e repita a observação."],
                    samples.Count,
                    true);
            }

            return new WorkloadDiagnosis(
                BottleneckClassification.Balanced,
                "Sem saturação sustentada",
                0.72,
                $"Em {samples.Count} janelas não houve pressão sustentada de CPU, GPU 3D, Video Encode, VRAM ou RAM.",
                ["Mantenha o estado atual; nenhuma alteração automática é necessária."],
                samples.Count,
                false);
        }

        if (activeSignals.Count >= 2)
        {
            string names = string.Join(" + ", activeSignals.Select(a => a.Name));
            double conf = Math.Round(Math.Min(0.85, activeSignals.Average(a => a.Score) * 0.85), 2);
            var recs = new List<string>
            {
                "Múltiplos recursos sob pressão simultânea: compare sessão A (jogo sozinho) vs B (jogo + carga secundária) antes de alterar configurações.",
                dominantSecondary is not null
                    ? $"Aplicação secundária ativa observada: {dominantSecondary}. Considere testar carga reduzida manualmente no próprio aplicativo."
                    : "Revise aplicativos abertos dispensáveis pelo usuário sem encerrar processos com dados não salvos."
            };
            return new WorkloadDiagnosis(
                BottleneckClassification.MixedContention,
                "Concorrência mista",
                conf,
                $"Sinais sustentados simultâneos em {samples.Count} janelas: {names}. Correlação observada, confirmar via teste A/B.",
                recs,
                samples.Count,
                false);
        }

        var top = activeSignals[0];
        double topConf = Math.Round(Math.Min(0.88, top.Score * 0.88), 2);
        var recommendations = top.Kind switch
        {
            BottleneckClassification.CpuContention => new List<string>
            {
                "CPU sustentada >= 85%: revise processos concorrentes do usuário e compare gravação por hardware vs software no próprio gravador.",
                "Nenhuma afinidade automática ou prioridade Realtime será aplicada (política de segurança)."
            },
            BottleneckClassification.VideoEncodeContention => new List<string>
            {
                "Motor Video Encode saturado >= 75%: teste manualmente bitrate/preset menor no gravador local em comparação A/B."
            },
            BottleneckClassification.VramPressure => new List<string>
            {
                "Uso de VRAM >= 90% do orçamento dedicado: considere testar qualidade de texturas ou fechar abas aceleradas por GPU."
            },
            BottleneckClassification.Gpu3DSaturation => new List<string>
            {
                "Motor GPU 3D >= 92%: limite de FPS no jogo pode ajudar a preservar folga para captura local sem alterar drivers."
            },
            BottleneckClassification.MemoryPressure => new List<string>
            {
                "RAM disponível < 1,5 GB com hard faults ativos: feche aplicativos dispensáveis escolhidos manualmente; standby cache não será purgado."
            },
            _ => new List<string> { "Compare sessões equivalentes A/B." }
        };

        return new WorkloadDiagnosis(
            top.Kind,
            top.Name,
            topConf,
            $"{top.Name} observada de forma sustentada em {samples.Count} janelas" +
            (dominantSecondary is not null ? $" com carga secundária '{dominantSecondary}'." : "."),
            recommendations,
            samples.Count,
            false);
    }
}
