using System.Diagnostics;
using System.IO;

namespace Nexcore.Desktop.Services;

public sealed record BrokerHealthResult(bool Available, string StatusLabel, string Details);

/// <summary>
/// Read-only self-check client for the companion Nexcore.AdminBroker.exe binary (AC19).
/// Never invokes elevation automatically; verifies binary presence and typed protocol handshake.
/// </summary>
public sealed class BrokerHealthClient
{
    public async Task<BrokerHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        string brokerPath = Path.Combine(AppContext.BaseDirectory, "Ignite.AdminBroker.exe");
        if (!File.Exists(brokerPath))
        {
            brokerPath = Path.Combine(AppContext.BaseDirectory, "Nexcore.AdminBroker.exe");
        }
        if (!File.Exists(brokerPath))
        {
            return new BrokerHealthResult(false, "Não localizado", $"Binário auxiliar Ignite.AdminBroker.exe ausente em {AppContext.BaseDirectory} (disponível no pacote publicado).");
        }

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = brokerPath,
                    Arguments = "--self-check",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            proc.Start();
            string output = await proc.StandardOutput.ReadToEndAsync(cancellationToken);
            await proc.WaitForExitAsync(cancellationToken);

            return proc.ExitCode == 0
                ? new BrokerHealthResult(true, "Operacional (tipado)", output.Trim())
                : new BrokerHealthResult(false, $"Erro ({proc.ExitCode})", "Falha no auto-diagnóstico do AdminBroker.");
        }
        catch (Exception ex)
        {
            return new BrokerHealthResult(false, "Indisponível", ex.Message);
        }
    }
}
