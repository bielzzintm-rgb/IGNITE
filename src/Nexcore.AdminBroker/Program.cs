using System.Runtime.InteropServices;
using System.Security.Principal;
using Nexcore.AdminBroker;

// C-03 security hardening: restrict native DLL search order to System32 BEFORE any Win32 P/Invoke
try { _ = NativeDllGuard.SetDefaultDllDirectories(0x00000800); } catch { /* ignore */ }

// Ignite.AdminBroker v5.5 — Minimal, typed, local-only elevated helper (no arbitrary shell, AC19, AC78, AC120, AC125, AC159-AC195).
string callerSid = WindowsIdentity.GetCurrent().User?.Value ?? string.Empty;
if (string.IsNullOrWhiteSpace(callerSid))
{
    Console.Error.WriteLine("ERR_NO_SID: Unable to identify current user.");
    return 1;
}

if (args.Contains("--self-check", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine($"IGNITE AdminBroker v6.0.1 | Protocol={BrokerConstants.ProtocolVersion} | AllowlistedOps={BrokerConstants.AllowlistedOperations.Count} | Mode=TypedVerifiedDispatch");
    return 0;
}

string pipeName = BrokerConstants.PipePrefix + Environment.ProcessId;
var validator = new BrokerRequestValidator(callerSid);
var dispatcher = new BrokerActionDispatcher();
var server = new BrokerPipeServer(pipeName, validator, (req, ct) => dispatcher.DispatchAsync(req, ct));

using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
await server.RunSingleRequestAsync(cts.Token);
return 0;

internal static class NativeDllGuard
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetDefaultDllDirectories(uint directoryFlags);
}
