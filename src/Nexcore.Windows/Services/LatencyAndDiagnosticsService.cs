using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using Nexcore.Core.Safety;

namespace Nexcore.Windows.Services;

public sealed record NetworkLatencyResult(
    string TargetHost,
    int SentCount,
    int ReceivedCount,
    double PacketLossPercent,
    double? AvgPingMs,
    double? MinPingMs,
    double? MaxPingMs,
    double? JitterMs,
    string Disclaimer,
    DateTimeOffset MeasuredUtc);

public sealed record OperationalEventItem(
    string LogSource,
    string Level,
    string Source,
    long EventId,
    DateTimeOffset TimeCreatedUtc,
    string RedactedMessage);

/// <summary>
/// Network latency diagnostics (F14, AC15) and sanitized operational diagnostics export (F16, AC17, AC25).
/// Never reads or clears Windows Security audit logs; redacts user/host/IP identifiers on export.
/// </summary>
public sealed class LatencyAndDiagnosticsService
{
    public static readonly IReadOnlyList<string> ApprovedDiagnosticTargets = ["1.1.1.1", "8.8.8.8", "9.9.9.9"];

    public async Task<NetworkLatencyResult> RunNetworkDiagnosticAsync(
        string targetHost = "1.1.1.1",
        int count = 8,
        CancellationToken cancellationToken = default)
    {
        string safeHost = ApprovedDiagnosticTargets.Contains(targetHost) ? targetHost : "1.1.1.1";
        int clampedCount = Math.Clamp(count, 4, 20);
        var rtts = new List<double>();
        int received = 0;

        using var ping = new Ping();
        for (int i = 0; i < clampedCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(safeHost, 1500);
                if (reply.Status == IPStatus.Success)
                {
                    received++;
                    rtts.Add(reply.RoundtripTime);
                }
            }
            catch
            {
                // Count as lost packet without crashing
            }

            if (i < clampedCount - 1)
            {
                await Task.Delay(200, cancellationToken);
            }
        }

        double lossPct = Math.Round((clampedCount - received) / (double)clampedCount * 100.0, 1);
        double? avg = rtts.Count > 0 ? Math.Round(rtts.Average(), 1) : null;
        double? min = rtts.Count > 0 ? Math.Round(rtts.Min(), 1) : null;
        double? max = rtts.Count > 0 ? Math.Round(rtts.Max(), 1) : null;
        double? jitter = null;
        if (rtts.Count >= 2)
        {
            double diffSum = 0;
            for (int i = 1; i < rtts.Count; i++) diffSum += Math.Abs(rtts[i] - rtts[i - 1]);
            jitter = Math.Round(diffSum / (rtts.Count - 1), 1);
        }

        return new NetworkLatencyResult(
            safeHost,
            clampedCount,
            received,
            lossPct,
            avg,
            min,
            max,
            jitter,
            "Diagnóstico de rede (ICMP). Latência de rede não equivale a frametime nem a input lag físico; NEXCORE não promete redução artificial de ping.",
            DateTimeOffset.UtcNow);
    }

    public IReadOnlyList<OperationalEventItem> ReadRecentOperationalEvents(int maxPerLog = 20)
    {
        var list = new List<OperationalEventItem>();
        // Strictly operational logs only — NEVER touch Security audit log!
        string[] allowedLogs = ["System", "Application"];
        string user = Environment.UserName;
        string host = Environment.MachineName;

        foreach (string logName in allowedLogs)
        {
            try
            {
                using var log = new EventLog(logName);
                int total = log.Entries.Count;
                int taken = 0;
                for (int i = total - 1; i >= 0 && taken < maxPerLog; i--)
                {
                    var entry = log.Entries[i];
                    if (entry.EntryType is not (EventLogEntryType.Error or EventLogEntryType.Warning))
                    {
                        continue;
                    }

                    string msg = entry.Message ?? string.Empty;
                    if (msg.Length > 220) msg = msg[..220] + "...";
                    msg = SafetyPolicy.RedactSensitiveText(msg.Replace('\r', ' ').Replace('\n', ' '), user, host);

                    list.Add(new OperationalEventItem(
                        logName,
                        entry.EntryType == EventLogEntryType.Error ? "Erro" : "Aviso",
                        entry.Source,
                        entry.InstanceId & 0xFFFF,
                        entry.TimeGenerated.ToUniversalTime(),
                        msg));
                    taken++;
                }
            }
            catch
            {
                // Access denied or log unavailable — fail safely
            }
        }

        return list.OrderByDescending(e => e.TimeCreatedUtc).Take(40).ToList();
    }

    public string ExportRedactedDiagnosticReport(
        string destinationPath,
        string osSummary,
        IReadOnlyList<OperationalEventItem> events)
    {
        string user = Environment.UserName;
        string host = Environment.MachineName;
        var sb = new StringBuilder();
        sb.AppendLine("# NEXCORE 2.1 — Relatório de Diagnóstico Local (Sanitizado)");
        sb.AppendLine($"Gerado em (UTC): {DateTimeOffset.UtcNow:O}");
        sb.AppendLine($"Sistema: {SafetyPolicy.RedactSensitiveText(osSummary, user, host)}");
        sb.AppendLine("Privacidade: Identificadores pessoais (usuário, hostname, SID, IP) redigidos automaticamente.");
        sb.AppendLine();
        sb.AppendLine("## Eventos Operacionais Recentes (System / Application)");
        foreach (var e in events)
        {
            sb.AppendLine($"- [{e.TimeCreatedUtc:yyyy-MM-dd HH:mm:ss}Z] [{e.LogSource}/{e.Level}] {e.Source} (ID {e.EventId}): {e.RedactedMessage}");
        }

        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(destinationPath, sb.ToString(), Encoding.UTF8);
        return destinationPath;
    }
}
