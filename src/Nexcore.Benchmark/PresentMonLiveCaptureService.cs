using System.Diagnostics;
using System.Globalization;
using Nexcore.Core.Contracts;

namespace Nexcore.Benchmark;

public sealed record LiveFpsSnapshot(
    bool IsCapturing,
    bool PresentMonBinaryAvailable,
    string SourceLabel,
    int? TargetPid,
    string TargetProcessName,
    string SwapChainLabel,
    double? PresentedFps,
    double? DisplayedFps,
    double? OnePercentLowFps,
    double? P99FrametimeMs,
    double? LatestFrametimeMs,
    int SampleCount,
    bool IsPreliminary,
    IReadOnlyList<double> RecentFrametimesMs,
    string StatusNote);

/// <summary>
/// External, zero-DLL-injection PresentMon CLI / ETW live frame-time capture adapter (IGNITE 4.0 F22, AC83-AC85).
/// Never injects hooks into game processes or anti-cheat. Separates Presented vs Displayed FPS,
/// tracks target PID + StartTimeUtc + SwapChain, and flags N &lt; 1000 as preliminary via Ignite40Contracts.CalculateFramesV4.
/// </summary>
public sealed class PresentMonLiveCaptureService : IDisposable
{
    private const int MaxRingSamples = 2000;
    private const int SparklinePoints = 60;

    private readonly object _sync = new();
    private readonly Queue<double> _presentedRing = new();
    private readonly Queue<double> _displayedRing = new();
    private NativeEtwFpsSession? _nativeEtw;

    private Process? _process;
    private CancellationTokenSource? _cts;
    private Task? _readerTask;
    private int? _targetPid;
    private DateTime? _targetStartUtc;
    private string _targetName = "Aguardando jogo DXGI/D3D";
    private string _swapChain = "N/D";
    private string _statusNote = "Pronto para captura ETW nativa sem injeção, PresentMon ou importação CSV.";
    private long _lastEtwEmitMs;
    private bool _disposed;

    public event EventHandler<LiveFpsSnapshot>? SnapshotUpdated;

    // H-05 fix: search ONLY trusted application / Program Files directories (NEVER arbitrary user-writable %PATH%), reject reparse points
    public static string? LocatePresentMonBinary()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "tools", "PresentMon.exe"),
            Path.Combine(AppContext.BaseDirectory, "tools", "PresentMonConsole.exe"),
            Path.Combine(programFiles, "Intel", "PresentMon", "PresentMon.exe"),
            Path.Combine(programFiles, "Intel", "PresentMon", "PresentMonConsole.exe")
        ];

        foreach (string path in candidates)
        {
            try
            {
                if (File.Exists(path) && !new FileInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return path;
                }
            }
            catch { /* skip inaccessible */ }
        }

        return null;
    }

    public LiveFpsSnapshot GetCurrentSnapshot()
    {
        lock (_sync)
        {
            bool available = LocatePresentMonBinary() is not null;
            bool etwRunning = _nativeEtw?.IsRunning == true;
            // M-07 fix: safely check process state under _sync
            bool procRunning = false;
            try { procRunning = _process is not null && !_process.HasExited; } catch { procRunning = false; }
            bool running = etwRunning || procRunning;

            double[] presentedArr = _presentedRing.ToArray();
            double[] displayedArr = _displayedRing.ToArray();

            var presMetrics = Ignite40Contracts.CalculateFramesV4(presentedArr);
            var dispMetrics = Ignite40Contracts.CalculateFramesV4(displayedArr);

            double[] spark = presentedArr.Length <= SparklinePoints
                ? presentedArr
                : presentedArr[^SparklinePoints..];

            string sourceLabel = etwRunning
                ? "Windows ETW DXGI/D3D9 nativo (sem injeção)"
                : procRunning
                    ? "PresentMon CLI/ETW (externo, sem injeção)"
                    : (presentedArr.Length > 0 ? "Amostras carregadas (CSV/sessão)" : "Inativo");

            return new LiveFpsSnapshot(
                IsCapturing: running,
                PresentMonBinaryAvailable: available || etwRunning,
                SourceLabel: sourceLabel,
                TargetPid: _targetPid,
                TargetProcessName: _targetName,
                SwapChainLabel: _swapChain,
                PresentedFps: presMetrics?.Fps,
                DisplayedFps: dispMetrics?.Fps,
                OnePercentLowFps: presMetrics?.OnePercentLowFps,
                P99FrametimeMs: presMetrics?.P99Ms,
                LatestFrametimeMs: presentedArr.Length > 0 ? presentedArr[^1] : null,
                SampleCount: presentedArr.Length,
                IsPreliminary: presMetrics?.Preliminary ?? true,
                RecentFrametimesMs: spark,
                StatusNote: _statusNote);
        }
    }

    /// <summary>
    /// Feeds real frametime intervals (e.g., from an imported PresentMon CSV or ETW session) into the live HUD buffer.
    /// </summary>
    public LiveFpsSnapshot LoadExternalSamples(
        string targetProcessName,
        IReadOnlyList<double> presentedMs,
        IReadOnlyList<double>? displayedMs = null,
        string swapChain = "SwapChain-0")
    {
        lock (_sync)
        {
            _presentedRing.Clear();
            _displayedRing.Clear();
            _targetName = string.IsNullOrWhiteSpace(targetProcessName) ? "Sessão CSV" : targetProcessName;
            _swapChain = swapChain;

            foreach (double ms in presentedMs)
            {
                if (double.IsFinite(ms) && ms > 0) EnqueueCapped(_presentedRing, ms);
            }

            if (displayedMs is not null)
            {
                foreach (double ms in displayedMs)
                {
                    if (double.IsFinite(ms) && ms > 0) EnqueueCapped(_displayedRing, ms);
                }
            }

            _statusNote = _presentedRing.Count < 1000
                ? $"Amostras reais carregadas ({_presentedRing.Count}; < 1000 = preliminar)."
                : $"Amostras reais carregadas ({_presentedRing.Count} quadros válidos).";
        }

        var snap = GetCurrentSnapshot();
        SnapshotUpdated?.Invoke(this, snap);
        return snap;
    }

    /// <summary>
    /// Starts built-in, zero-DLL-injection Windows ETW DXGI/D3D9/DWM capture automatically tracking
    /// the active foreground game window (e.g., VALORANT, CS2, Fortnite) without requiring external PresentMon.exe.
    /// </summary>
    public (bool Started, string Message) StartAutoLiveCapture(int? targetPid = null)
    {
        StopCapture();

        lock (_sync)
        {
            _presentedRing.Clear();
            _displayedRing.Clear();
            _targetPid = targetPid;
            _targetName = targetPid.HasValue ? $"PID {targetPid.Value}" : "Auto (janela em foco)";
            _swapChain = "ETW/DXGI Nativo";
            _lastEtwEmitMs = 0;
        }

        var session = new NativeEtwFpsSession(OnNativeEtwFrameInterval);
        var (started, _, msg) = session.Start(targetPid);
        if (started)
        {
            lock (_sync)
            {
                _nativeEtw = session;
                _statusNote = msg;
            }
            SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
            return (true, msg);
        }

        session.Dispose();
        lock (_sync) { _statusNote = msg; }
        SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
        return (false, msg);
    }

    private void OnNativeEtwFrameInterval(int pid, string processName, double intervalMs, bool isDirectDxgiOrD3d9)
    {
        bool emit = false;
        lock (_sync)
        {
            if (_targetPid != pid)
            {
                _presentedRing.Clear();
                _displayedRing.Clear();
                _targetPid = pid;
                _targetName = processName;
                _swapChain = isDirectDxgiOrD3d9 ? "ETW/DXGI-D3D9" : "ETW/DWM";
            }

            EnqueueCapped(_presentedRing, intervalMs);
            // H-06 fix (AC83-AC85): NEVER duplicate PresentStart into _displayedRing; DisplayedFps stays honestly N/D unless real display-flip timestamps are captured!

            _statusNote = _presentedRing.Count < 1000
                ? $"Capturando ETW nativo (sem injeção): {_targetName} ({_presentedRing.Count} quadros • preliminar)."
                : $"Capturando ETW nativo (sem injeção): {_targetName} ({_presentedRing.Count} quadros).";

            long nowMs = Environment.TickCount64;
            if (nowMs - _lastEtwEmitMs >= 350)
            {
                _lastEtwEmitMs = nowMs;
                emit = true;
            }
        }

        if (emit)
        {
            SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
        }
    }

    /// <summary>
    /// Starts live capture for a specific PID + StartTimeUtc without DLL injection.
    /// Uses built-in Windows ETW DXGI/D3D9 consumer first, or external PresentMon CLI if installed.
    /// </summary>
    public (bool Started, string Message) StartLiveCapture(int targetPid, DateTime expectedStartTimeUtc, string processName)
    {
        StopCapture();

        // Revalidate PID + StartTimeUtc before starting ETW capture
        try
        {
            using var target = Process.GetProcessById(targetPid);
            if (Math.Abs((target.StartTime.ToUniversalTime() - expectedStartTimeUtc).TotalSeconds) > 2.0)
            {
                return (false, "Identidade PID+StartTimeUtc divergiu; captura cancelada.");
            }
        }
        catch
        {
            return (false, $"Processo alvo PID {targetPid} não está mais ativo.");
        }

        // Prefer built-in native ETW DXGI/D3D9 capture (zero external binary required)
        var nativeTry = StartAutoLiveCapture(targetPid);
        if (nativeTry.Started)
        {
            lock (_sync) { _targetName = processName; }
            return nativeTry;
        }

        string? binPath = LocatePresentMonBinary();
        if (binPath is null)
        {
            lock (_sync)
            {
                _statusNote = $"{nativeTry.Message} Binário opcional PresentMon.exe também não localizado; use importação CSV.";
            }
            SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
            return (false, _statusNote);
        }

        lock (_sync)
        {
            _presentedRing.Clear();
            _displayedRing.Clear();
            _targetPid = targetPid;
            _targetStartUtc = expectedStartTimeUtc;
            _targetName = processName;
            _swapChain = "ETW/DXGI";
            _statusNote = $"Capturando via PresentMon externo para '{processName}' (PID {targetPid})...";
        }

        var psi = new ProcessStartInfo
        {
            FileName = binPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("--output_stdout");
        psi.ArgumentList.Add("--stop_existing_session");
        psi.ArgumentList.Add("--process_id");
        psi.ArgumentList.Add(targetPid.ToString(CultureInfo.InvariantCulture));

        try
        {
            var cts = new CancellationTokenSource();
            var proc = Process.Start(psi);
            if (proc is null)
            {
                cts.Dispose();
                return (false, "Falha ao iniciar PresentMon externo.");
            }

            lock (_sync)
            {
                _cts = cts;
                _process = proc;
            }
            // H-07 fix: asynchronously drain StandardError so pipe buffer can never deadlock child process
            _ = Task.Run(async () => { try { await proc.StandardError.ReadToEndAsync(cts.Token).ConfigureAwait(false); } catch { } });
            _readerTask = Task.Run(() => ReadPresentMonStdoutLoopAsync(proc, cts.Token));
            SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
            return (true, _statusNote);
        }
        catch (Exception ex)
        {
            StopCapture();
            lock (_sync) { _statusNote = $"Falha ao iniciar PresentMon (pode requerer permissão ETW): {ex.Message}"; }
            SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
            return (false, _statusNote);
        }
    }

    public void StopCapture()
    {
        NativeEtwFpsSession? etw;
        Process? proc;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            etw = _nativeEtw;
            _nativeEtw = null;
            proc = _process;
            cts = _cts;
            _process = null;
            _cts = null;
        }

        try { etw?.Dispose(); } catch { /* ignore */ }
        try { cts?.Cancel(); } catch { /* ignore */ }
        try
        {
            if (proc is not null && !proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch { /* ignore */ }
        finally
        {
            try { proc?.Dispose(); } catch { /* ignore */ }
            try { cts?.Dispose(); } catch { /* ignore */ }
        }
    }

    private async Task ReadPresentMonStdoutLoopAsync(Process proc, CancellationToken ct)
    {
        int msBetweenPresentsIdx = -1;
        int msBetweenDisplayIdx = -1;
        int swapChainIdx = -1;
        long lastEmitMs = Environment.TickCount64;

        try
        {
            while (!ct.IsCancellationRequested && !proc.HasExited)
            {
                string? line = await proc.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                string[] cols = line.Split(',');
                if (msBetweenPresentsIdx < 0)
                {
                    for (int i = 0; i < cols.Length; i++)
                    {
                        string h = cols[i].Trim();
                        if (h.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase) ||
                            h.Equals("FrameTime", StringComparison.OrdinalIgnoreCase))
                            msBetweenPresentsIdx = i;
                        else if (h.Equals("MsBetweenDisplayChange", StringComparison.OrdinalIgnoreCase))
                            msBetweenDisplayIdx = i;
                        else if (h.Equals("SwapChainAddress", StringComparison.OrdinalIgnoreCase))
                            swapChainIdx = i;
                    }
                    continue;
                }

                string? pinnedSwapChain = null;
                bool added = false;
                lock (_sync)
                {
                    // L-03 fix: pin to primary SwapChainAddress to avoid mixing multi-swapchain frametimes
                    if (swapChainIdx >= 0 && swapChainIdx < cols.Length && !string.IsNullOrWhiteSpace(cols[swapChainIdx]))
                    {
                        string sc = cols[swapChainIdx].Trim();
                        if (_swapChain == "ETW/DXGI" || _swapChain == "N/D") _swapChain = sc;
                        pinnedSwapChain = _swapChain;
                        if (!string.Equals(sc, pinnedSwapChain, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }

                    if (msBetweenPresentsIdx < cols.Length &&
                        double.TryParse(cols[msBetweenPresentsIdx], NumberStyles.Float, CultureInfo.InvariantCulture, out double presMs) &&
                        double.IsFinite(presMs) && presMs > 0)
                    {
                        EnqueueCapped(_presentedRing, presMs);
                        added = true;
                    }

                    if (msBetweenDisplayIdx >= 0 && msBetweenDisplayIdx < cols.Length &&
                        double.TryParse(cols[msBetweenDisplayIdx], NumberStyles.Float, CultureInfo.InvariantCulture, out double dispMs) &&
                        double.IsFinite(dispMs) && dispMs > 0)
                    {
                        EnqueueCapped(_displayedRing, dispMs);
                    }
                }

                // Coalesce UI/HUD updates to at most ~2 Hz to keep overhead minimal
                long nowMs = Environment.TickCount64;
                if (added && nowMs - lastEmitMs >= 500)
                {
                    lastEmitMs = nowMs;
                    SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
                }
            }
        }
        catch (OperationCanceledException) { /* expected on stop */ }
        catch (Exception ex)
        {
            lock (_sync) { _statusNote = $"Captura PresentMon encerrada: {ex.Message}"; }
        }
        finally
        {
            SnapshotUpdated?.Invoke(this, GetCurrentSnapshot());
        }
    }

    private static void EnqueueCapped(Queue<double> queue, double val)
    {
        if (queue.Count >= MaxRingSamples) queue.Dequeue();
        queue.Enqueue(val);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopCapture();
    }
}
