using Nexcore.Core.Contracts;

namespace Nexcore.Core.Optimization;

public enum DataOriginKind
{
    Real,
    Estimated,
    Unmeasured
}

/// <summary>
/// Explicit flow states required by catalog/flow_contract.json (AC54-AC57).
/// </summary>
public enum FlowPhaseState
{
    Idle,
    Discovering,
    PlanReady,
    AwaitingConsent,
    Preparing,
    Applying,
    Verifying,
    Done,
    Partial,
    Cancelled,
    Blocked,
    RestartPending
}

public sealed record SystemHealthScore(
    int? Score,
    string GradeLabel,
    string Summary,
    DataOriginKind Origin,
    IReadOnlyList<string> Factors);

public sealed record GuidedPlanWorkUnit(
    string UnitId,
    string Category,
    string Title,
    string Scope,
    RiskLevel Risk,
    bool IncludedInOneClick,
    string Reason);

public sealed record FrozenTempCleanupItem(
    string FullPath,
    string Category,
    long SizeBytes,
    DateTimeOffset LastWriteUtc);

public sealed record GuidedOptimizationPlan(
    Guid CorrelationId,
    string ScenarioGoal,
    string PlanHash,
    DateTimeOffset PreparedUtc,
    IReadOnlyList<GuidedPlanWorkUnit> ActionableUnits,
    IReadOnlyList<GuidedPlanWorkUnit> ExcludedOrBlockedUnits,
    string Summary,
    IReadOnlyList<FrozenTempCleanupItem>? FrozenTempCandidates = null);

public sealed record GuidedStepProgress(
    FlowPhaseState PhaseState,
    int AttemptedUnits,
    int VerifiedUnits,
    int? TotalUnits,
    int? Percent,
    bool IsIndeterminate,
    string StepTitle,
    string Subtask,
    string ElapsedLabel,
    string SecurityStatus,
    bool CanCancel,
    IReadOnlyList<string> CompletedItems);

public sealed record OptimizationReportItem(
    string Category,
    string Title,
    string Detail,
    string RiskBadge,
    bool IsReversible,
    bool RequiresReboot,
    DataOriginKind Origin);

public sealed record BeforeAfterMetricRow(
    string MetricName,
    string BeforeValue,
    string AfterValue,
    string DeltaSummary,
    DataOriginKind Origin);

public sealed record GuidedOptimizationReport(
    Guid CorrelationId,
    string PlanHash,
    string? SnapshotId,
    FlowPhaseState TerminalState,
    bool WasCancelled,
    int AttemptedUnits,
    int VerifiedUnits,
    DateTimeOffset CompletedUtc,
    TimeSpan Duration,
    IReadOnlyList<OptimizationReportItem> ChangedItems,
    IReadOnlyList<OptimizationReportItem> UnchangedOrBlockedItems,
    IReadOnlyList<OptimizationReportItem> RebootRequiredItems,
    IReadOnlyList<OptimizationReportItem> ReversibleItems,
    IReadOnlyList<BeforeAfterMetricRow> BeforeAfterComparison,
    string ExecutiveSummary);

public static class SystemHealthScoreCalculator
{
    /// <summary>
    /// Computes an honest, explainable readiness indicator (0–100) exclusively from real measured signals.
    /// Returns null (Unmeasured) when core telemetry is not yet available; never invents values.
    /// </summary>
    public static SystemHealthScore Compute(
        double? cpuPercent,
        double? ramUsagePercent,
        double? ramAvailableGb,
        double? primaryDiskUsedPercent,
        double? hardFaultsPerSec,
        int conflictingOptimizersCount,
        bool journalHealthy,
        int eligibleTempFilesCount)
    {
        if (!cpuPercent.HasValue || !ramUsagePercent.HasValue)
        {
            return new SystemHealthScore(
                null,
                "Coletando",
                "Aguardando leitura real de CPU e memória.",
                DataOriginKind.Unmeasured,
                ["Sensores básicos em inicialização (sem dados fictícios)."]);
        }

        double score = 100.0;
        var factors = new List<string>();

        if (cpuPercent.Value > 85) { score -= 22; factors.Add($"CPU elevada ({cpuPercent.Value:F0}%)"); }
        else if (cpuPercent.Value > 60) { score -= 10; factors.Add($"CPU moderada ({cpuPercent.Value:F0}%)"); }
        else { factors.Add($"CPU estável ({cpuPercent.Value:F0}%)"); }

        if (ramAvailableGb.HasValue && ramAvailableGb.Value < 1.5)
        {
            score -= 22;
            factors.Add($"RAM disponível crítica ({ramAvailableGb.Value:F1} GB)");
        }
        else if (ramUsagePercent.Value > 82)
        {
            score -= 12;
            factors.Add($"Uso de RAM alto ({ramUsagePercent.Value:F0}%)");
        }
        else
        {
            factors.Add($"RAM saudável ({ramUsagePercent.Value:F0}% em uso)");
        }

        if (primaryDiskUsedPercent.HasValue && primaryDiskUsedPercent.Value > 90)
        {
            score -= 15;
            factors.Add($"Disco principal quase cheio ({primaryDiskUsedPercent.Value:F0}%)");
        }
        else if (primaryDiskUsedPercent.HasValue && primaryDiskUsedPercent.Value > 80)
        {
            score -= 6;
            factors.Add($"Disco principal com pouca folga ({primaryDiskUsedPercent.Value:F0}%)");
        }

        if (hardFaultsPerSec.HasValue && hardFaultsPerSec.Value > 25)
        {
            score -= 10;
            factors.Add($"Hard faults ativos ({hardFaultsPerSec.Value:F0}/s)");
        }

        if (conflictingOptimizersCount > 0)
        {
            score -= 8;
            factors.Add($"{conflictingOptimizersCount} otimizador(es) concorrente(s) ativo(s)");
        }

        if (!journalHealthy)
        {
            score -= 15;
            factors.Add("Journal de recuperação requer verificação");
        }

        if (eligibleTempFilesCount > 50)
        {
            score -= 3;
            factors.Add($"{eligibleTempFilesCount} arquivos temporários revisáveis");
        }

        int finalScore = (int)System.Math.Round(System.Math.Clamp(score, 0, 100));
        string grade = finalScore switch
        {
            >= 85 => "Estável",
            >= 68 => "Bom",
            >= 50 => "Atenção",
            _ => "Pressão elevada"
        };

        string summary = finalScore switch
        {
            >= 85 => "Sistema estável e pronto para análise ou jogos.",
            >= 68 => "Bom estado geral; existem oportunidades seguras para revisar.",
            >= 50 => "Pressão moderada detectada em recursos do sistema.",
            _ => "Gargalo ou pressão ativa detectada; revise os alertas prioritários."
        };

        return new SystemHealthScore(finalScore, grade, summary, DataOriginKind.Real, factors);
    }
}
