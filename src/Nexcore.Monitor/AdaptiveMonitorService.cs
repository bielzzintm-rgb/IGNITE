using System.Diagnostics;
using System.Threading.Channels;
using Nexcore.Core.Contracts;
using Nexcore.Hardware.Native;
using Nexcore.Hardware.Providers;

namespace Nexcore.Monitor;

public sealed record TelemetryPipelineDiagnostics(
    long Epoch,
    long LastSequence,
    int ActiveIntervalMs,
    double? LastAgeMs,
    double? P95AgeMs,
    double? P95RenderMs,
    long PublishedCount,
    long DroppedCount,
    long StaleRejectedCount,
    bool IsWarming,
    DateTimeOffset CapturedUtc);

public sealed record TelemetryFrame(
    DateTimeOffset CapturedUtc,
    CpuMetricsSnapshot Cpu,
    CpuTopologySnapshot CpuTopology,
    MemoryMetricsSnapshot Memory,
    IReadOnlyList<GpuAdapterInfo> Gpus,
    IReadOnlyList<StorageVolumeInfo> Storage,
    IReadOnlyList<ProcessSample> Processes,
    ProcessWindowCounts ProcessWindow,
    IReadOnlyList<string> ConflictingOptimizers,
    IReadOnlyList<DetectedWorkloadApp> DetectedLiveApps,
    IReadOnlyList<double> CpuHistory,
    IReadOnlyList<double> GpuHistory,
    IReadOnlyList<double> RamHistory,
    IReadOnlyList<double> EncoderHistory,
    long Epoch = 1,
    long Sequence = 0,
    DateTimeOffset WindowStartUtc = default,
    long SampledMonotonicMs = 0,
    IReadOnlyList<PhysicalDiskActivityInfo>? PhysicalDisks = null,
    Metric<double>? PrimaryDiskActivePercent = null,
    bool IsWarming = false);

/// <summary>
/// IGNITE 5.5 Unified Synchronized Telemetry Publisher (AC198-AC206, docs/13_METRICAS_SINCRONIZADAS.md).
/// - Single unprivileged persistent collector with monotonic Sequence &amp; Epoch.
/// - Publishes immutable snapshots over a bounded Channel (Capacity=1, DropOldest / latest-wins).
/// - Separates PhysicalDisk Active (%) from GetDiskFreeSpaceEx Volume Occupancy (%).
/// - Tracks real p95 age, p95 UI ingest->render latency, dropped samples and stale rejections.
/// </summary>
public sealed class AdaptiveMonitorService : IDisposable
{
    private readonly HardwareMetricsProvider _hardware;
    private readonly ProcessMonitorProvider _processes;
    private readonly NativeCpuTopologyReader _cpuTopology;
    private readonly Queue<double> _cpuHistory = new();
    private readonly Queue<double> _gpuHistory = new();
    private readonly Queue<double> _ramHistory = new();
    private readonly Queue<double> _encHistory = new();
    private readonly Queue<double> _ageSamplesMs = new();
    private readonly Queue<double> _renderSamplesMs = new();
    private readonly object _lock = new();
    private readonly object _captureLock = new();
    private readonly Channel<TelemetryFrame> _latestChannel;

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private int _activeIntervalMs = 850;
    private int _backgroundIntervalMs = 10000;
    private bool _isBackground;
    private bool _isPaused;
    private bool _isBenchmarkOrGamingReduced;
    private bool _disposed;

    private long _epoch = 1;
    private long _sequence;
    private long _publishedCount;
    private long _droppedCount;
    private long _staleRejectedCount;
    private DateTimeOffset _lastWindowEndUtc = DateTimeOffset.UtcNow;
    private DateTimeOffset _lastStorageSampleUtc = DateTimeOffset.MinValue;
    private bool _lastWarming;

    public bool IsPaused => _isPaused;
    public event EventHandler<TelemetryFrame>? FrameUpdated;
    public TelemetryFrame? LatestFrame { get; private set; }
    public ChannelReader<TelemetryFrame> SnapshotReader => _latestChannel.Reader;

    public AdaptiveMonitorService(
        HardwareMetricsProvider hardware,
        ProcessMonitorProvider processes,
        NativeCpuTopologyReader? cpuTopology = null)
    {
        _hardware = hardware;
        _processes = processes;
        _cpuTopology = cpuTopology ?? new NativeCpuTopologyReader();
        _latestChannel = Channel.CreateBounded<TelemetryFrame>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = false,
            SingleReader = false
        });
    }

    public void ConfigureIntervals(int activeMs, int backgroundMs)
    {
        _activeIntervalMs = Math.Clamp(activeMs, 500, 10000);
        _backgroundIntervalMs = Math.Clamp(backgroundMs, 5000, 60000);
    }

    public void SetBackgroundMode(bool isBackground) => _isBackground = isBackground;
    public void SetPaused(bool paused) => _isPaused = paused;
    public void SetReducedCadenceMode(bool reduced) => _isBenchmarkOrGamingReduced = reduced;

    public void NotifyPowerResume()
    {
        // P1-5 fix: synchronize epoch increment + PDH reset under _captureLock so pre-resume data is never stamped with post-resume epoch
        lock (_captureLock)
        {
            Interlocked.Increment(ref _epoch);
            _hardware.ResetPdhAfterPowerEvent();
        }
    }

    public void RecordUiRenderLatency(double snapshotAgeMs, double renderMs)
    {
        if (!double.IsFinite(snapshotAgeMs) || !double.IsFinite(renderMs)) return;
        lock (_lock)
        {
            EnqueueCapped(_ageSamplesMs, Math.Max(0, snapshotAgeMs), 120);
            EnqueueCapped(_renderSamplesMs, Math.Max(0, renderMs), 120);
        }
    }

    public void RecordStaleOrOutOfOrderReject() => Interlocked.Increment(ref _staleRejectedCount);

    public TelemetryPipelineDiagnostics GetDiagnostics()
    {
        lock (_lock)
        {
            double? lastAge = _ageSamplesMs.Count > 0 ? _ageSamplesMs.Last() : null;
            return new TelemetryPipelineDiagnostics(
                Epoch: Interlocked.Read(ref _epoch),
                LastSequence: Interlocked.Read(ref _sequence),
                ActiveIntervalMs: _activeIntervalMs,
                LastAgeMs: lastAge.HasValue ? Math.Round(lastAge.Value, 1) : null,
                P95AgeMs: ComputeP95(_ageSamplesMs),
                P95RenderMs: ComputeP95(_renderSamplesMs),
                PublishedCount: Interlocked.Read(ref _publishedCount),
                DroppedCount: Interlocked.Read(ref _droppedCount),
                StaleRejectedCount: Interlocked.Read(ref _staleRejectedCount),
                IsWarming: _lastWarming,
                CapturedUtc: DateTimeOffset.UtcNow);
        }
    }

    public TelemetryFrame CaptureNow(bool includeHeavyLists = true)
    {
        TelemetryFrame frame;
        lock (_captureLock)
        {
            long ep = Interlocked.Read(ref _epoch);
            var windowStart = _lastWindowEndUtc;
            var pdhSample = _hardware.SamplePhysicalDiskAndCpuPdh();
            var cpu = _hardware.SampleCpu(pdhSample);
            var topology = includeHeavyLists || LatestFrame is null
                ? _cpuTopology.ReadSnapshot()
                : LatestFrame.CpuTopology;
            var mem = _hardware.SampleMemory();
            var gpus = _hardware.SampleGpus();

            var nowUtc = DateTimeOffset.UtcNow;
            IReadOnlyList<StorageVolumeInfo> storage;
            if (LatestFrame is null || (nowUtc - _lastStorageSampleUtc).TotalSeconds >= 30 || includeHeavyLists)
            {
                storage = _hardware.SampleStorage();
                _lastStorageSampleUtc = nowUtc;
            }
            else
            {
                storage = LatestFrame.Storage;
            }

            IReadOnlyList<ProcessSample> procs;
            ProcessWindowCounts windowCounts;
            IReadOnlyList<string> conflicts;
            IReadOnlyList<DetectedWorkloadApp> liveApps;

            if (includeHeavyLists || LatestFrame is null)
            {
                var sweep = _processes.CaptureProcessSweep(60);
                procs = sweep.TopProcesses;
                windowCounts = sweep.WindowCounts;
                conflicts = sweep.ConflictingOptimizers;
                liveApps = sweep.LiveApps;
            }
            else
            {
                procs = LatestFrame.Processes;
                windowCounts = LatestFrame.ProcessWindow;
                conflicts = LatestFrame.ConflictingOptimizers;
                liveApps = LatestFrame.DetectedLiveApps;
            }

            var primaryGpu = gpus.Count > 0 ? gpus[0] : null;
            double[] cpuHist, gpuHist, ramHist, encHist;
            lock (_lock)
            {
                EnqueueCapped(_cpuHistory, cpu.UsagePercent.HasValidValue ? cpu.UsagePercent.Value : null, 60);
                EnqueueCapped(_gpuHistory, primaryGpu?.Utilization3DPercent.HasValidValue == true ? primaryGpu.Utilization3DPercent.Value : null, 60);
                EnqueueCapped(_ramHistory, mem.UsagePercent.HasValidValue ? mem.UsagePercent.Value : null, 60);
                EnqueueCapped(_encHistory, primaryGpu?.VideoEncodePercent.HasValidValue == true ? primaryGpu.VideoEncodePercent.Value : null, 60);

                cpuHist = _cpuHistory.ToArray();
                gpuHist = _gpuHistory.ToArray();
                ramHist = _ramHistory.ToArray();
                encHist = _encHistory.ToArray();
                _lastWarming = pdhSample.IsWarming;
            }

            long seq = Interlocked.Increment(ref _sequence);
            var publishedUtc = DateTimeOffset.UtcNow;
            long monoMs = Stopwatch.GetTimestamp() * 1000L / Stopwatch.Frequency;
            _lastWindowEndUtc = publishedUtc;

            frame = new TelemetryFrame(
                publishedUtc,
                cpu,
                topology,
                mem,
                gpus,
                storage,
                procs,
                windowCounts,
                conflicts,
                liveApps,
                cpuHist,
                gpuHist,
                ramHist,
                encHist,
                Epoch: ep,
                Sequence: seq,
                WindowStartUtc: windowStart,
                SampledMonotonicMs: monoMs,
                PhysicalDisks: pdhSample.PhysicalDisks,
                PrimaryDiskActivePercent: pdhSample.PrimaryDiskActivePercent,
                IsWarming: pdhSample.IsWarming);

            LatestFrame = frame;
            Interlocked.Increment(ref _publishedCount);
            if (_latestChannel.Reader.Count > 0)
            {
                Interlocked.Increment(ref _droppedCount);
            }
            _latestChannel.Writer.TryWrite(frame);
        }

        // Dispatch sequentially via dedicated lock so concurrent CaptureNow cannot deliver out-of-order frames
        lock (_lock)
        {
            FrameUpdated?.Invoke(this, frame);
        }
        return frame;
    }

    public void Start()
    {
        if (_cts is not null || _disposed) return;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        int tick = 0;
        while (!token.IsCancellationRequested)
        {
            if (!_isPaused)
            {
                try
                {
                    // Process cadence ~2s (tick 0, 1, then every 2 ticks at 1s interval) per metrics_policy.json
                    bool includeHeavy = !_isBackground && !_isBenchmarkOrGamingReduced && (tick == 0 || tick == 1 || tick % 2 == 0);
                    CaptureNow(includeHeavy);
                    tick++;
                }
                catch
                {
                    // Fault isolation: provider error never crashes UI (AC17)
                }
            }

            int delay = _isPaused
                ? 2000
                : _isBackground
                    ? _backgroundIntervalMs
                    : (tick == 1 && _lastWarming)
                        ? 250
                        : (_isBenchmarkOrGamingReduced ? Math.Max(_activeIntervalMs * 2, 1800) : _activeIntervalMs);

            try
            {
                await Task.Delay(delay, token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                break;
            }
        }
    }

    private static void EnqueueCapped(Queue<double> queue, double? value, int cap)
    {
        if (!value.HasValue || !double.IsFinite(value.Value)) return;
        queue.Enqueue(value.Value);
        while (queue.Count > cap) queue.Dequeue();
    }

    private static double? ComputeP95(Queue<double> samples)
    {
        if (samples.Count == 0) return null;
        double[] sorted = samples.ToArray();
        Array.Sort(sorted);
        int idx = Math.Clamp((int)Math.Ceiling(0.95 * sorted.Length) - 1, 0, sorted.Length - 1);
        return Math.Round(sorted[idx], 1);
    }

    public void Dispose()
    {
        CancellationTokenSource? ctsToDispose;
        Task? loop;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            ctsToDispose = _cts;
            _cts = null;
            loop = _loopTask;
        }
        try { ctsToDispose?.Cancel(); } catch { /* ignore */ }
        _latestChannel.Writer.TryComplete();
        // P1-5 fix: never block caller/UI thread with .Wait(250); dispose CTS cleanly after loop exits
        if (loop is not null && !loop.IsCompleted)
        {
            _ = loop.ContinueWith(_ => { try { ctsToDispose?.Dispose(); } catch { } }, TaskScheduler.Default);
        }
        else
        {
            try { ctsToDispose?.Dispose(); } catch { }
        }
    }
}
