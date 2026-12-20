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
    private const long LiveFpsWindowMs = 800;
    private const int MaxRecentWindowSamples = 300;
    private const long LiveEmitIntervalMs = 180;

    private readonly object _sync = new();
    private readonly Queue<double> _presentedRing = new();
    private readonly Queue<double> _displayedRing = new();
    private readonly Queue<(long TickMs, double IntervalMs)> _recentPresentedWindow = new();
    private readonly Queue<(long TickMs, double IntervalMs)> _recentDisplayedWindow = new();
    private NativeEtwFpsSession? _nativeEtw;

    private Process? _process;
    private CancellationTokenSource? _cts;
    private Task? _readerTask;
    private int? _targetPid;
    private DateTime? _targetStartUtc;
    private string _targetName = "Aguardando um jogo abrir";
    private string _swapChain = "N/D";
    private string _statusNote = "Pronto para medir FPS ao vivo em modo seguro ou importar arquivo de teste.";
    private long _lastEtwEmitMs;
    private long _lastLiveFrameTickMs;
    private bool _hasLiveFrames;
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

    public LiveFpsSnapshot GetCurrentSnapshot(long? nowTickMsOverride = null)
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

            // Fast sliding 0.8s window for instantaneous live FPS (drops from 144 -> 40 FPS show 40 FPS within <1s instead of 50s!)
            long nowMs = nowTickMsOverride ?? Environment.TickCount64;
            double? instantPresentedFps = presMetrics?.Fps;
            double? instantDisplayedFps = dispMetrics?.Fps;

            if (_hasLiveFrames && _recentPresentedWindow.Count > 0)
            {
                long referenceNow = Math.Max(nowMs, _lastLiveFrameTickMs);
                PruneRecentWindow(_recentPresentedWindow, referenceNow, LiveFpsWindowMs);
                double? fastFps = ComputeInstantFps(_recentPresentedWindow);
                if (fastFps.HasValue)
                    instantPresentedFps = fastFps.Value;
            }

            if (_hasLiveFrames && _recentDisplayedWindow.Count > 0)
            {
                long referenceNow = Math.Max(nowMs, _lastLiveFrameTickMs);
                PruneRecentWindow(_recentDisplayedWindow, referenceNow, LiveFpsWindowMs);
                double? fastDisp = ComputeInstantFps(_recentDisplayedWindow);
                if (fastDisp.HasValue)
                    instantDisplayedFps = fastDisp.Value;
            }

            double[] spark = presentedArr.Length <= SparklinePoints
                ? presentedArr
                : presentedArr[^SparklinePoints..];

            string sourceLabel = etwRunning
                ? "Medidor ao vivo do Windows (modo seguro)"
                : procRunning
                    ? "PresentMon externo (modo seguro)"
                    : (presentedArr.Length > 0 ? "Amostras carregadas" : "Inativo");

            return new LiveFpsSnapshot(
                IsCapturing: running,
                PresentMonBinaryAvailable: available || etwRunning,
                SourceLabel: sourceLabel,
                TargetPid: _targetPid,
                TargetProcessName: _targetName,
                SwapChainLabel: _swapChain,
                PresentedFps: instantPresentedFps,
                DisplayedFps: instantDisplayedFps,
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
            _recentPresentedWindow.Clear();
            _recentDisplayedWindow.Clear();
            _hasLiveFrames = false;
            _targetName = string.IsNullOrWhiteSpace(targetProcessName) ? "Sessão de teste" : targetProcessName;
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
            _recentPresentedWindow.Clear();
            _recentDisplayedWindow.Clear();
            _hasLiveFrames = false;
            _targetPid = targetPid;
            _targetName = targetPid.HasValue ? $"Jogo #{targetPid.Value}" : "Automático (janela do jogo)";
            _swapChain = "Modo seguro";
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

    private void OnNativeEtwFrameInterval(int pid, string processName, double intervalMs, bool isDirectDxgiOrD3d9) =>
        IngestLiveFrameSample(pid, processName, intervalMs, isDirectDxgiOrD3d9, tickMsOverride: null);

    /// <summary>
    /// Ingests a live frame interval into both the 2,000-frame statistical buffer (1% Low / P99)
    /// and the fast 800 ms sliding window used for instantaneous live FPS responsiveness.
    /// </summary>
    public void IngestLiveFrameSample(int pid, string processName, double intervalMs, bool isDirectDxgiOrD3d9, long? tickMsOverride = null)
    {
        if (!double.IsFinite(intervalMs) || intervalMs <= 0) return;
        bool emit = false;
        long nowMs = tickMsOverride ?? Environment.TickCount64;

        lock (_sync)
        {
            if (_targetPid != pid)
            {
                _presentedRing.Clear();
                _displayedRing.Clear();
                _recentPresentedWindow.Clear();
                _recentDisplayedWindow.Clear();
                _targetPid = pid;
                _targetName = processName;
                _swapChain = isDirectDxgiOrD3d9 ? "Direto" : "Janela";
            }

            EnqueueCapped(_presentedRing, intervalMs);
            EnqueueRecentWindow(_recentPresentedWindow, nowMs, intervalMs);
            _hasLiveFrames = true;
            _lastLiveFrameTickMs = nowMs;
            // H-06 fix (AC83-AC85): NEVER duplicate PresentStart into _displayedRing; DisplayedFps stays honestly N/D unless real display-flip timestamps are captured!

            _statusNote = _presentedRing.Count < 1000
                ? $"Medindo {_targetName} ao vivo ({_presentedRing.Count} quadros • calibrando estatísticas)."
                : $"Medindo {_targetName} ao vivo ({_presentedRing.Count} quadros • estável).";

            if (nowMs - _lastEtwEmitMs >= LiveEmitIntervalMs)
            {
                _lastEtwEmitMs = nowMs;
                emit = true;
            }
        }

        if (emit)
        {
            SnapshotUpdated?.Invoke(this, GetCurrentSnapshot(nowMs));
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
                        long sampleTick = Environment.TickCount64;
                        EnqueueCapped(_presentedRing, presMs);
                        EnqueueRecentWindow(_recentPresentedWindow, sampleTick, presMs);
                        _hasLiveFrames = true;
                        _lastLiveFrameTickMs = sampleTick;
                        added = true;
                    }

                    if (msBetweenDisplayIdx >= 0 && msBetweenDisplayIdx < cols.Length &&
                        double.TryParse(cols[msBetweenDisplayIdx], NumberStyles.Float, CultureInfo.InvariantCulture, out double dispMs) &&
                        double.IsFinite(dispMs) && dispMs > 0)
                    {
                        long sampleTick = Environment.TickCount64;
                        EnqueueCapped(_displayedRing, dispMs);
                        EnqueueRecentWindow(_recentDisplayedWindow, sampleTick, dispMs);
                    }
                }

                // Coalesce UI/HUD updates to ~5.5 Hz for snappy real-time FPS responsiveness with minimal CPU
                long nowMs = Environment.TickCount64;
                if (added && nowMs - lastEmitMs >= LiveEmitIntervalMs)
                {
                    lastEmitMs = nowMs;
                    SnapshotUpdated?.Invoke(this, GetCurrentSnapshot(nowMs));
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

    private static void EnqueueRecentWindow(Queue<(long TickMs, double IntervalMs)> window, long tickMs, double intervalMs)
    {
        window.Enqueue((tickMs, intervalMs));
        PruneRecentWindow(window, tickMs, LiveFpsWindowMs);
    }

    private static void PruneRecentWindow(Queue<(long TickMs, double IntervalMs)> window, long nowTickMs, long maxAgeMs)
    {
        while (window.Count > MaxRecentWindowSamples)
            window.Dequeue();

        // Keep at least 3 recent frames so low FPS (e.g. 10-40 FPS) stays smooth without collapsing to N/D
        while (window.Count > 3 && nowTickMs - window.Peek().TickMs > maxAgeMs)
            window.Dequeue();
    }

    private static double? ComputeInstantFps(Queue<(long TickMs, double IntervalMs)> window)
    {
        if (window.Count == 0) return null;
        double sum = 0;
        int n = 0;
        foreach (var (_, ms) in window)
        {
            if (double.IsFinite(ms) && ms > 0)
            {
                sum += ms;
                n++;
            }
        }
        if (n == 0 || sum <= 0) return null;
        return Math.Round(1000.0 * n / sum, 1);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopCapture();
    }
}
