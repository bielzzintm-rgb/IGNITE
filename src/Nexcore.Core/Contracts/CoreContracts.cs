namespace Nexcore.Core.Contracts;

public enum CapabilityState
{
    Supported,
    Unsupported,
    Unknown,
    Managed,
    PermissionDenied,
    Conflict
}

public sealed record CapabilityResult(
    string FeatureId,
    CapabilityState State,
    string Reason,
    string Provider,
    string OsBuild,
    string Architecture,
    string Evidence)
{
    public bool IsSupported => State == CapabilityState.Supported;

    public static CapabilityResult Unavailable(
        string featureId,
        CapabilityState state,
        string reason,
        string provider) =>
        new(
            featureId,
            state,
            reason,
            provider,
            Environment.OSVersion.Version.ToString(),
            System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
            "probe_failed_closed");
}

public enum MetricQuality
{
    Valid,
    Stale,
    Unavailable,
    Estimated
}

public sealed record Metric<T>(
    T? Value,
    string Unit,
    DateTimeOffset TimestampUtc,
    TimeSpan SampleWindow,
    string Provider,
    MetricQuality Quality,
    string? Note = null)
{
    public bool HasValidValue => Quality is MetricQuality.Valid or MetricQuality.Estimated && Value is not null;

    public string FormatDisplay(Func<T, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        return HasValidValue && Value is not null ? formatter(Value) : "N/D";
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Typed factory methods for Metric<T>.")]
    public static Metric<T> Unavailable(string unit, string provider, string? note = null) =>
        new(default, unit, DateTimeOffset.UtcNow, TimeSpan.Zero, provider, MetricQuality.Unavailable, note);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Typed factory methods for Metric<T>.")]
    public static Metric<T> Valid(T value, string unit, TimeSpan window, string provider, string? note = null) =>
        new(value, unit, DateTimeOffset.UtcNow, window, provider, MetricQuality.Valid, note);
}

public enum RiskLevel
{
    R0, // Read-only
    R1, // Reversible documented preference
    R2, // Not fully reversible (temp cleanup, official uninstall, graceful close)
    R3  // Prohibited in NEXCORE
}

public enum ActionMode
{
    ReadOnly,
    Candidate,
    Approved,
    Prohibited
}

public enum RollbackKind
{
    None,
    CompareAndSwap
}

public enum OperationState
{
    Discovered,
    Planned,
    AwaitingConsent,
    Prepared,
    Applying,
    Verifying,
    Verified,
    Skipped,
    Denied,
    Failed,
    Partial,
    RebootPending,
    RollbackPending,
    RolledBack,
    Conflict,
    ManualRecovery
}

public sealed record ActionDefinition(
    string Id,
    string Module,
    RiskLevel Risk,
    ActionMode Mode,
    IReadOnlyList<string> SourceIds,
    IReadOnlyList<string> AcIds,
    RollbackKind Rollback,
    string Description,
    bool Approved,
    bool Automatic,
    IReadOnlyList<string> Prerequisites,
    string Verification,
    IReadOnlyList<string>? Dependencies = null,
    IReadOnlyList<string>? ConflictsWith = null);

public sealed record PlannedAction(
    ActionDefinition Definition,
    string Scope,
    string CurrentStateSummary,
    string DesiredStateSummary,
    bool RequiresElevation,
    bool IsReversible,
    bool RequiresReboot,
    CapabilityResult Capability);

public sealed record ExecutionPlan(
    Guid PlanId,
    string PlanHash,
    DateTimeOffset CreatedUtc,
    DateTimeOffset ExpiresUtc,
    IReadOnlyList<PlannedAction> Actions,
    IReadOnlyList<string> Warnings)
{
    public bool IsExpired(DateTimeOffset nowUtc) => nowUtc > ExpiresUtc;
}

public sealed record ActionExecutionResult(
    string ActionId,
    Guid CorrelationId,
    OperationState FinalState,
    bool Succeeded,
    string Summary,
    string? SnapshotId,
    DateTimeOffset CompletedUtc,
    string? ErrorCode = null);

public interface ICapabilityProbe
{
    string ProviderName { get; }
    Task<CapabilityResult> ProbeAsync(string featureId, CancellationToken cancellationToken = default);
}
