namespace Nexcore.AdminBroker;

public static class BrokerConstants
{
    public const int ProtocolVersion = 1;
    public const int MaxPayloadBytes = 32 * 1024; // 32 KiB strict cap
    public const int MaxClockSkewSeconds = 60;
    public const string PipePrefix = "IGNITE_AdminBroker_v1_";

    public static readonly IReadOnlySet<string> AllowlistedOperations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "broker.ping",
        "power.plan.switch",
        "power.profile.maximum",
        "power.parking.profile",
        "startup.thirdparty.preference",
        "storage.temp.confirmed",
        "gaming.rules.apply",
        "apps.uninstall.official",
        "drivers.update.selected",
        "app.update.install",
        // IGNITE 5.1 Saúde do PC typed operations
        "repair.dism.check",
        "repair.dism.scan",
        "repair.dism.restore",
        "repair.sfc.verify",
        "repair.sfc.repair",
        "storage.disk.scan",
        "storage.component.analyze",
        "storage.component.cleanup",
        "security.vault.isolate",
        // IGNITE 5.1.1 / 5.5 typed operations (DNS, CPU Boost, Independent Drivers, Optional Services)
        "power.profile.balanced",
        "power.profile.adaptive",
        "power.profile.restore",
        "network.dns.apply",
        "network.dns.restore",
        "network.dns.automatic",
        "network.dns.flush",
        "drivers.package.install",
        "drivers.rollback.selected",
        "debloat.services.apply",
        "debloat.services.restore",
        // IGNITE 6.0 typed operations (AC213-AC245: selective SCM manual/disable/restore, factory CPU boost, R2 hibernation)
        "service.optional.native.manual",
        "service.optional.native.disable",
        "service.restore.selected",
        "power.profile.boost.factory",
        "system.hibernate.disable",
        "system.hibernate.restore"
    };
}

public sealed record BrokerRequest(
    int ProtocolVersion,
    string OperationId,
    string Nonce,
    Guid CorrelationId,
    DateTimeOffset IssuedUtc,
    string CallerSid,
    bool DryRun,
    Dictionary<string, string> Parameters);

public sealed record BrokerResponse(
    bool Accepted,
    string StatusCode,
    string Message,
    Guid CorrelationId,
    string? SnapshotId = null,
    DateTimeOffset ProcessedUtc = default,
    bool VerifiedByReadback = false,
    string? BeforeValue = null,
    string? AfterValue = null);
