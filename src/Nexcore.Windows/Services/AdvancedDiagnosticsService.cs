using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexcore.Core.Migration;

namespace Nexcore.Windows.Services;

public sealed record EtwCaptureOutcome(
    bool Succeeded,
    string? OutputEtlPath,
    TimeSpan Duration,
    string Summary);

public sealed record ObsLocalStatsSnapshot(
    bool Connected,
    double? ActiveFps,
    double? AverageFrameRenderTimeMs,
    long? RenderSkippedFrames,
    long? RenderTotalFrames,
    long? OutputSkippedFrames,
    long? OutputTotalFrames,
    string TikTokDroppedFramesNote,
    string StatusSummary);

/// <summary>
/// IGNITE 4.0 Advanced Diagnostics (F24, docs/04_DESEMPENHO_AVANCADO.md, AC86-AC88):
/// 1) On-demand, strictly bounded, cancellable WPR/ETW diagnostic trace (NEVER runs continuously in background).
/// 2) Optional localhost-only read-only OBS WebSocket v5 client (GetStats) with DPAPI (CryptProtectData) secret protection.
/// 3) Honest N/D reporting for TikTok Live Studio dropped frames when no official API is available.
/// </summary>
public sealed class AdvancedDiagnosticsService
{
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        nint ppszDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint hMem);

    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("IGNITE_4.0_OBS_LOCAL_DPAPI_ENTROPY_v1");

    /// <summary>
    /// Encrypts a local user secret using Windows DPAPI (CurrentUser + app-specific entropy) and zeroes plaintext buffers (M-08).
    /// </summary>
    public static string ProtectUserSecretBase64(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return string.Empty;
        byte[] raw = Encoding.UTF8.GetBytes(plaintext);
        nint inBuf = Marshal.AllocHGlobal(raw.Length);
        nint entBuf = Marshal.AllocHGlobal(DpapiEntropy.Length);
        try
        {
            Marshal.Copy(raw, 0, inBuf, raw.Length);
            Marshal.Copy(DpapiEntropy, 0, entBuf, DpapiEntropy.Length);
            var inBlob = new DATA_BLOB { cbData = raw.Length, pbData = inBuf };
            var entBlob = new DATA_BLOB { cbData = DpapiEntropy.Length, pbData = entBuf };
            nint entPtr = Marshal.AllocHGlobal(Marshal.SizeOf<DATA_BLOB>());
            try
            {
                Marshal.StructureToPtr(entBlob, entPtr, false);
                if (!CryptProtectData(ref inBlob, "IGNITE_OBS_LOCAL", entPtr, nint.Zero, nint.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                {
                    throw new InvalidOperationException($"DPAPI CryptProtectData falhou (Win32={Marshal.GetLastWin32Error()}).");
                }
                try
                {
                    byte[] encrypted = new byte[outBlob.cbData];
                    Marshal.Copy(outBlob.pbData, encrypted, 0, outBlob.cbData);
                    return Convert.ToBase64String(encrypted);
                }
                finally
                {
                    if (outBlob.pbData != nint.Zero) LocalFree(outBlob.pbData);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(entPtr);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
            for (int i = 0; i < raw.Length; i++) Marshal.WriteByte(inBuf, i, 0);
            Marshal.FreeHGlobal(inBuf);
            Marshal.FreeHGlobal(entBuf);
        }
    }

    public static string UnprotectUserSecretBase64(string protectedBase64)
    {
        if (string.IsNullOrWhiteSpace(protectedBase64)) return string.Empty;
        byte[] enc = Convert.FromBase64String(protectedBase64);
        nint inBuf = Marshal.AllocHGlobal(enc.Length);
        nint entBuf = Marshal.AllocHGlobal(DpapiEntropy.Length);
        nint entPtr = Marshal.AllocHGlobal(Marshal.SizeOf<DATA_BLOB>());
        try
        {
            Marshal.Copy(enc, 0, inBuf, enc.Length);
            Marshal.Copy(DpapiEntropy, 0, entBuf, DpapiEntropy.Length);
            var inBlob = new DATA_BLOB { cbData = enc.Length, pbData = inBuf };
            var entBlob = new DATA_BLOB { cbData = DpapiEntropy.Length, pbData = entBuf };
            Marshal.StructureToPtr(entBlob, entPtr, false);
            if (!CryptUnprotectData(ref inBlob, nint.Zero, entPtr, nint.Zero, nint.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
            {
                throw new InvalidOperationException($"DPAPI CryptUnprotectData falhou (Win32={Marshal.GetLastWin32Error()}).");
            }
            byte[] plain = new byte[outBlob.cbData];
            try
            {
                Marshal.Copy(outBlob.pbData, plain, 0, outBlob.cbData);
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
                if (outBlob.pbData != nint.Zero)
                {
                    for (int i = 0; i < outBlob.cbData; i++) Marshal.WriteByte(outBlob.pbData, i, 0);
                    LocalFree(outBlob.pbData);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inBuf);
            Marshal.FreeHGlobal(entBuf);
            Marshal.FreeHGlobal(entPtr);
        }
    }

    /// <summary>
    /// Runs a strictly bounded, cancellable on-demand WPR/ETW trace capture (10–60s) into %LOCALAPPDATA%\IGNITE\diagnostics\.
    /// Requires administrative privileges for kernel/DPC/ISR providers; fails cleanly without leaving sessions running.
    /// </summary>
    public async Task<EtwCaptureOutcome> RunBoundedWprCaptureAsync(
        int durationSeconds = 15,
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        int clampedSec = Math.Clamp(durationSeconds, 5, 60);
        string wprExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wpr.exe");
        if (!File.Exists(wprExe))
        {
            return new EtwCaptureOutcome(false, null, TimeSpan.Zero, "wpr.exe não encontrado neste Windows.");
        }

        string outDir = outputDirectory ?? Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "diagnostics");
        Directory.CreateDirectory(outDir);
        string etlPath = Path.Combine(outDir, $"ignite_trace_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.etl");

        var sw = Stopwatch.StartNew();
        var (startRc, startErr) = await RunWprCommandAsync(wprExe, ["-start", "GeneralProfile", "-filemode"], cancellationToken).ConfigureAwait(false);
        if (startRc != 0)
        {
            return new EtwCaptureOutcome(false, null, sw.Elapsed,
                $"WPR não iniciado (código {startRc}; captura DPC/ISR requer privilégio administrativo ou ausência de sessão ETW ativa). {startErr}".Trim());
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(clampedSec), cancellationToken).ConfigureAwait(false);
            var (stopRc, stopErr) = await RunWprCommandAsync(wprExe, ["-stop", etlPath, "IGNITE 4.0 Bounded Trace"], CancellationToken.None).ConfigureAwait(false);
            sw.Stop();
            if (stopRc == 0 && File.Exists(etlPath))
            {
                long sizeKb = new FileInfo(etlPath).Length / 1024;
                return new EtwCaptureOutcome(true, etlPath, sw.Elapsed,
                    $"Captura WPR/ETW concluída ({clampedSec}s, {sizeKb:N0} KB) em {etlPath}.");
            }
            return new EtwCaptureOutcome(false, null, sw.Elapsed,
                $"Falha ao finalizar captura WPR (código {stopRc}): {stopErr}".Trim());
        }
        catch (OperationCanceledException)
        {
            using var cancelTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            _ = await RunWprCommandAsync(wprExe, ["-cancel"], cancelTimeout.Token).ConfigureAwait(false);
            sw.Stop();
            return new EtwCaptureOutcome(false, null, sw.Elapsed, "Captura WPR/ETW cancelada pelo usuário; sessão encerrada com limpeza.");
        }
        catch (Exception ex)
        {
            // M-08 fix: always cancel active kernel ETW session on unexpected failure
            using var cancelTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { _ = await RunWprCommandAsync(wprExe, ["-cancel"], cancelTimeout.Token).ConfigureAwait(false); } catch { /* ignore */ }
            sw.Stop();
            return new EtwCaptureOutcome(false, null, sw.Elapsed, $"Erro na captura WPR/ETW (sessão encerrada): {ex.Message}");
        }
    }

    /// <summary>
    /// Queries localhost-only OBS Studio WebSocket v5 (read-only GetStats). Never connects to remote hosts.
    /// </summary>
    public async Task<ObsLocalStatsSnapshot> QueryLocalObsStatsAsync(
        int port = 4455,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        const string tikTokNote = "TikTok Live Studio: quadros descartados = N/D (sem API oficial local; monitorado apenas por CPU/GPU/RAM do processo).";
        int safePort = Math.Clamp(port, 1024, 65535);
        var uri = new Uri($"ws://127.0.0.1:{safePort}");

        using var ws = new ClientWebSocket();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));

        try
        {
            await ws.ConnectAsync(uri, timeoutCts.Token).ConfigureAwait(false);

            // 1. Read Hello (op=0)
            string helloJson = await ReceiveTextAsync(ws, timeoutCts.Token).ConfigureAwait(false);
            using var helloDoc = JsonDocument.Parse(helloJson);
            var d = helloDoc.RootElement.GetProperty("d");

            string? authResponse = null;
            if (d.TryGetProperty("authentication", out var authEl))
            {
                if (string.IsNullOrEmpty(password))
                {
                    return new ObsLocalStatsSnapshot(false, null, null, null, null, null, null, tikTokNote,
                        "OBS WebSocket local exige senha configurada.");
                }
                string challenge = authEl.GetProperty("challenge").GetString() ?? "";
                string salt = authEl.GetProperty("salt").GetString() ?? "";
                authResponse = ComputeObsV5Auth(password, salt, challenge);
            }

            // 2. Send Identify (op=1, eventSubscriptions=0 read-only)
            object identify = authResponse is null
                ? new { op = 1, d = new { rpcVersion = 1, eventSubscriptions = 0 } }
                : new { op = 1, d = new { rpcVersion = 1, authentication = authResponse, eventSubscriptions = 0 } };
            await SendTextAsync(ws, JsonSerializer.Serialize(identify), timeoutCts.Token).ConfigureAwait(false);

            // 3. Read Identified (op=2)
            string idResp = await ReceiveTextAsync(ws, timeoutCts.Token).ConfigureAwait(false);
            using var idDoc = JsonDocument.Parse(idResp);
            if (idDoc.RootElement.GetProperty("op").GetInt32() != 2)
            {
                return new ObsLocalStatsSnapshot(false, null, null, null, null, null, null, tikTokNote,
                    "Falha na autenticação do OBS WebSocket local.");
            }

            // 4. Send GetStats (op=6) — strictly read-only
            var req = new { op = 6, d = new { requestType = "GetStats", requestId = "ignite-stats-1" } };
            await SendTextAsync(ws, JsonSerializer.Serialize(req), timeoutCts.Token).ConfigureAwait(false);

            string statsResp = await ReceiveTextAsync(ws, timeoutCts.Token).ConfigureAwait(false);
            using var statsDoc = JsonDocument.Parse(statsResp);
            var data = statsDoc.RootElement.GetProperty("d").GetProperty("responseData");

            double? fps = data.TryGetProperty("activeFps", out var e1) ? e1.GetDouble() : null;
            double? renderMs = data.TryGetProperty("averageFrameRenderTime", out var e2) ? e2.GetDouble() : null;
            long? renderSkip = data.TryGetProperty("renderSkippedFrames", out var e3) ? e3.GetInt64() : null;
            long? renderTotal = data.TryGetProperty("renderTotalFrames", out var e4) ? e4.GetInt64() : null;
            long? outSkip = data.TryGetProperty("outputSkippedFrames", out var e5) ? e5.GetInt64() : null;
            long? outTotal = data.TryGetProperty("outputTotalFrames", out var e6) ? e6.GetInt64() : null;

            // M-08 fix: bounded 1s timeout on CloseAsync so stalled localhost peer cannot hang indefinitely
            using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", closeCts.Token).ConfigureAwait(false); } catch { /* ignore */ }

            return new ObsLocalStatsSnapshot(
                true, fps, renderMs, renderSkip, renderTotal, outSkip, outTotal, tikTokNote,
                $"OBS WebSocket local conectado (127.0.0.1:{safePort}) — {fps:F1} FPS, render {renderMs:F2} ms.");
        }
        catch (Exception ex)
        {
            return new ObsLocalStatsSnapshot(false, null, null, null, null, null, null, tikTokNote,
                $"OBS WebSocket local (127.0.0.1:{safePort}) indisponível: {ex.Message}");
        }
    }

    private static string ComputeObsV5Auth(string password, string salt, string challenge)
    {
        byte[] secretHash = SHA256.HashData(Encoding.UTF8.GetBytes(password + salt));
        string b64Secret = Convert.ToBase64String(secretHash);
        byte[] authHash = SHA256.HashData(Encoding.UTF8.GetBytes(b64Secret + challenge));
        return Convert.ToBase64String(authHash);
    }

    private static async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
    }

    private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (res.MessageType == WebSocketMessageType.Close) break;
            ms.Write(buffer, 0, res.Count);
            if (res.EndOfMessage || ms.Length > 64 * 1024) break;
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static async Task<(int ExitCode, string StdErr)> RunWprCommandAsync(string wprExe, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = wprExe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi);
        if (proc is null) return (-1, "Process.Start retornou null.");
        // H-07 fix: drain both stdout & stderr concurrently before WaitForExitAsync
        var outTask = proc.StandardOutput.ReadToEndAsync(ct);
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync(ct)).ConfigureAwait(false);
        return (proc.ExitCode, errTask.Result);
    }
}
