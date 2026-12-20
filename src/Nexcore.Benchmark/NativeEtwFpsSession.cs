using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Nexcore.Benchmark;

/// <summary>
/// Built-in, zero-DLL-injection, anti-cheat-safe Windows ETW DXGI / D3D9 / DWM live frame-time consumer (IGNITE 5.1 F22).
/// Uses ONLY official Windows advapi32.dll ETW APIs (StartTraceW / EnableTraceEx2 / OpenTraceW / ProcessTrace)
/// — identical to Intel PresentMon's telemetry source, without requiring an external PresentMon.exe binary.
/// Automatically tracks the active foreground window process (ignoring IGNITE itself and Windows desktop shell)
/// OR locks to an explicitly selected target PID.
/// </summary>
public sealed class NativeEtwFpsSession : IDisposable
{
    private const string SessionName = "IGNITE_LiveFps_ETW_v51";

    private static readonly Guid DxgiProviderGuid = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9ProviderGuid = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");

    // DXGI Present Start / MultiplaneOverlay Present Start / D3D9 Present Start
    private const ushort DxgiEventPresentStart = 42;
    private const ushort DxgiEventPresentMpoStart = 55;
    private const ushort D3D9EventPresentStart = 1;

    private const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
    private const uint EVENT_TRACE_CONTROL_STOP = 1;
    private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
    private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
    private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
    private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
    private const ulong INVALID_PROCESSTRACE_HANDLE = ulong.MaxValue;

    private static readonly HashSet<string> IgnoredShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "IGNITE", "explorer", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
        "TextInputHost", "LockApp", "ApplicationFrameHost", "Taskmgr", "dwm", "csrss", "Idle", "System"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct WNODE_HEADER
    {
        public uint BufferSize;
        public uint ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct EVENT_TRACE_PROPERTIES
    {
        public WNODE_HEADER Wnode;
        public uint BufferSize;
        public uint MinimumBuffers;
        public uint MaximumBuffers;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint FlushTimer;
        public uint EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public nint LoggerThreadId;
        public uint LogFileNameOffset;
        public uint LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_DESCRIPTOR
    {
        public ushort Id;
        public byte Version;
        public byte Channel;
        public byte Level;
        public byte Opcode;
        public ushort Task;
        public ulong Keyword;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_HEADER
    {
        public ushort Size;
        public ushort HeaderType;
        public ushort Flags;
        public ushort EventProperty;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid ProviderId;
        public EVENT_DESCRIPTOR EventDescriptor;
        public ulong ProcessorTime;
        public Guid ActivityId;
    }

    // Exact Windows SDK evntrace.h x64 structs for EVENT_TRACE_LOGFILEW
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TIME_ZONE_INFORMATION
    {
        public int Bias;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public ushort[] StandardName;
        public SYSTEMTIME StandardDate;
        public int StandardBias;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public ushort[] DaylightName;
        public SYSTEMTIME DaylightDate;
        public int DaylightBias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACE_LOGFILE_HEADER
    {
        public uint BufferSize;
        public uint Version;
        public uint ProviderVersion;
        public uint NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint BuffersWritten;
        public Guid LogInstanceGuid;
        public nint LoggerName;
        public nint LogFileName;
        public TIME_ZONE_INFORMATION TimeZone;
        public long BootTime;
        public long PerfFreq;
        public long StartTime;
        public uint ReservedFlags;
        public uint BuffersLost;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_HEADER
    {
        public ushort Size;
        public ushort FieldTypeFlags;
        public uint Version;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid Guid;
        public ulong ProcessorTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE
    {
        public EVENT_TRACE_HEADER Header;
        public uint InstanceId;
        public uint ParentInstanceId;
        public Guid ParentGuid;
        public nint MofData;
        public uint MofLength;
        public uint ClientContext;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EventRecordCallback(nint eventRecordPtr);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint BufferCallback(nint logfilePtr);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct EVENT_TRACE_LOGFILEW
    {
        public string? LogFileName;
        public string? LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint ProcessTraceMode;
        public EVENT_TRACE CurrentEvent;
        public TRACE_LOGFILE_HEADER LogfileHeader;
        public nint BufferCallback;
        public uint BufferSize;
        public uint Filled;
        public uint EventsLost;
        public nint EventRecordCallback;
        public uint IsKernelTrace;
        public nint Context;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint StartTraceW(out ulong sessionHandle, string instanceName, nint properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ControlTraceW(ulong sessionHandle, string instanceName, nint properties, uint controlCode);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint EnableTraceEx2(
        ulong traceHandle,
        ref Guid providerId,
        uint controlCode,
        byte level,
        ulong matchAnyKeyword,
        ulong matchAllKeyword,
        uint timeout,
        nint enableParameters);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW logfile);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint ProcessTrace(ulong[] handleArray, uint handleCount, nint startTime, nint endTime);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint CloseTrace(ulong traceHandle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    private readonly Action<int, string, double, bool> _onFrameInterval;
    private readonly int _ownPid = Environment.ProcessId;
    private readonly double _qpcToMs = 1000.0 / Stopwatch.Frequency;
    private readonly object _lifecycleLock = new();
    private readonly object _stateLock = new();

    private ulong _sessionHandle;
    private ulong _consumerHandle = INVALID_PROCESSTRACE_HANDLE;
    private Thread? _consumerThread;
    private EventRecordCallback? _callbackPin;
    private BufferCallback? _bufferCallbackPin;
    private volatile bool _running;
    private volatile int _pinnedPid; // 0 = auto-follow foreground window
    private int _activePid;
    private string _activeProcessName = "Aguardando jogo DXGI/D3D";
    private long _lastPresentQpc;
    private long _lastFgCheckMs;
    private int _cachedForegroundPid;
    private string _cachedForegroundName = string.Empty;
    private bool _disposed;

    public bool IsRunning => _running;
    public int ActivePid => _activePid;
    public string ActiveProcessName => _activeProcessName;

    public NativeEtwFpsSession(Action<int, string, double, bool> onFrameInterval)
    {
        _onFrameInterval = onFrameInterval ?? throw new ArgumentNullException(nameof(onFrameInterval));
    }

    public (bool Started, uint Win32Error, string Message) Start(int? targetPid = null)
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return (false, 0, "Sessão ETW já encerrada.");
            StopLocked();

            _pinnedPid = targetPid ?? 0;
            _activePid = targetPid ?? 0;
            _lastPresentQpc = 0;
            _activeProcessName = targetPid.HasValue ? TryGetProcessName(targetPid.Value) : "Automático (janela do jogo)";

            int propsSize = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>() + 1024;
            nint pProps = Marshal.AllocHGlobal(propsSize);
            try
            {
                ZeroMemory(pProps, propsSize);
                WriteTraceProperties(pProps, propsSize);
                _ = ControlTraceW(0, SessionName, pProps, EVENT_TRACE_CONTROL_STOP);

                ZeroMemory(pProps, propsSize);
                WriteTraceProperties(pProps, propsSize);
                uint rc = StartTraceW(out ulong sessionHandle, SessionName, pProps);
                if (rc != 0)
                {
                    string msg = rc == 5
                        ? "A medição de FPS ao vivo precisa de permissão de monitoramento de desempenho ou execução como administrador."
                        : $"Não foi possível iniciar o medidor de FPS ao vivo (código {rc}).";
                    return (false, rc, msg);
                }

                _sessionHandle = sessionHandle;

                // H-06 fix: enable ONLY DXGI + D3D9 (remove unused DwmCore flood) and verify return codes
                Guid gDxgi = DxgiProviderGuid;
                Guid gD3d9 = D3D9ProviderGuid;
                uint rcDxgi = EnableTraceEx2(_sessionHandle, ref gDxgi, EVENT_CONTROL_CODE_ENABLE_PROVIDER, 4, 0, 0, 0, nint.Zero);
                uint rcD3d9 = EnableTraceEx2(_sessionHandle, ref gD3d9, EVENT_CONTROL_CODE_ENABLE_PROVIDER, 4, 0, 0, 0, nint.Zero);
                if (rcDxgi != 0 && rcD3d9 != 0)
                {
                    StopSessionInternal();
                    return (false, rcDxgi, $"Falha ao habilitar provedores ETW DXGI/D3D9 (Win32 {rcDxgi}/{rcD3d9}).");
                }

                EventRecordCallback cbPin = OnEventRecord;
                BufferCallback bufPin = _ => _running ? 1u : 0u;
                _callbackPin = cbPin;
                _bufferCallbackPin = bufPin;

                var logFile = new EVENT_TRACE_LOGFILEW
                {
                    LoggerName = SessionName,
                    ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD,
                    EventRecordCallback = Marshal.GetFunctionPointerForDelegate(cbPin),
                    BufferCallback = Marshal.GetFunctionPointerForDelegate(bufPin),
                    LogfileHeader = new TRACE_LOGFILE_HEADER
                    {
                        TimeZone = new TIME_ZONE_INFORMATION
                        {
                            StandardName = new ushort[32],
                            DaylightName = new ushort[32]
                        }
                    }
                };

                ulong consumer = OpenTraceW(ref logFile);
                if (consumer == INVALID_PROCESSTRACE_HANDLE)
                {
                    uint openErr = (uint)Marshal.GetLastWin32Error();
                    StopSessionInternal();
                    return (false, openErr, $"Falha ao abrir consumidor ETW em tempo real (Win32 {openErr}).");
                }

                _consumerHandle = consumer;
                _running = true;

                // H-06 fix: pass consumer handle + keep delegate pins alive until ProcessTrace truly exits!
                _consumerThread = new Thread(() => RunConsumerLoop(consumer, cbPin, bufPin))
                {
                    IsBackground = true,
                    Name = "IGNITE-ETW-FPS",
                    Priority = ThreadPriority.BelowNormal
                };
                _consumerThread.Start();

                return (true, 0, $"Medidor de FPS ao vivo ativo (modo seguro • {_activeProcessName}).");
            }
            finally
            {
                Marshal.FreeHGlobal(pProps);
            }
        }
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            StopLocked();
        }
    }

    private void StopLocked()
    {
        _running = false;
        StopSessionInternal();

        var t = _consumerThread;
        _consumerThread = null;
        if (t is not null && t.IsAlive && t != Thread.CurrentThread)
        {
            try { t.Join(3000); } catch { /* ignore */ }
        }
    }

    private void StopSessionInternal()
    {
        // H-06 fix: ALWAYS stop the trace session (ControlTraceW STOP) BEFORE closing the consumer handle (CloseTrace)!
        ulong sh = Interlocked.Exchange(ref _sessionHandle, 0);
        if (sh != 0)
        {
            int propsSize = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>() + 1024;
            nint pProps = Marshal.AllocHGlobal(propsSize);
            try
            {
                ZeroMemory(pProps, propsSize);
                WriteTraceProperties(pProps, propsSize);
                _ = ControlTraceW(sh, SessionName, pProps, EVENT_TRACE_CONTROL_STOP);
            }
            catch { /* ignore */ }
            finally
            {
                Marshal.FreeHGlobal(pProps);
            }
        }

        ulong ch = Interlocked.Exchange(ref _consumerHandle, INVALID_PROCESSTRACE_HANDLE);
        if (ch != INVALID_PROCESSTRACE_HANDLE)
        {
            try { _ = CloseTrace(ch); } catch { /* ignore */ }
        }
    }

    private void RunConsumerLoop(ulong handle, EventRecordCallback cbPin, BufferCallback bufPin)
    {
        try
        {
            if (handle == INVALID_PROCESSTRACE_HANDLE) return;
            _ = ProcessTrace([handle], 1, nint.Zero, nint.Zero);
        }
        catch
        {
            // Expected on session stop
        }
        finally
        {
            _running = false;
            GC.KeepAlive(cbPin);
            GC.KeepAlive(bufPin);
        }
    }

    private void OnEventRecord(nint eventRecordPtr)
    {
        if (!_running || eventRecordPtr == nint.Zero) return;

        var header = Marshal.PtrToStructure<EVENT_HEADER>(eventRecordPtr);
        int pid = (int)header.ProcessId;
        if (pid <= 4 || pid == _ownPid) return;

        bool isDxgiPresent = header.ProviderId == DxgiProviderGuid &&
                             (header.EventDescriptor.Id == DxgiEventPresentStart ||
                              header.EventDescriptor.Id == DxgiEventPresentMpoStart);
        bool isD3d9Present = header.ProviderId == D3D9ProviderGuid &&
                             header.EventDescriptor.Id == D3D9EventPresentStart;

        if (!isDxgiPresent && !isD3d9Present) return;

        int pinned = _pinnedPid;
        if (pinned > 0)
        {
            if (pid != pinned) return;
        }
        else
        {
            RefreshForegroundProcessIfDue();
            int fgPid = _cachedForegroundPid;
            if (fgPid <= 4 || fgPid == _ownPid || pid != fgPid) return;
        }

        long qpc = header.TimeStamp;
        double deltaMs = 0;
        string procName;

        lock (_stateLock)
        {
            if (pid != _activePid)
            {
                _activePid = pid;
                _activeProcessName = pinned > 0 ? TryGetProcessName(pid) : (_cachedForegroundName.Length > 0 ? _cachedForegroundName : TryGetProcessName(pid));
                _lastPresentQpc = qpc;
                return;
            }

            if (_lastPresentQpc > 0 && qpc > _lastPresentQpc)
            {
                deltaMs = (qpc - _lastPresentQpc) * _qpcToMs;
            }
            _lastPresentQpc = qpc;
            procName = _activeProcessName;
        }

        // Ignore sub-0.25ms duplicate callbacks (e.g. MPO+Present pair) and >500ms alt-tab/loading pauses
        if (deltaMs is > 0.25 and < 500.0)
        {
            _onFrameInterval(pid, procName, deltaMs, isDxgiPresent || isD3d9Present);
        }
    }

    private void RefreshForegroundProcessIfDue()
    {
        long nowMs = Environment.TickCount64;
        if (nowMs - _lastFgCheckMs < 400) return;
        _lastFgCheckMs = nowMs;

        try
        {
            nint hwnd = GetForegroundWindow();
            if (hwnd == nint.Zero) return;
            _ = GetWindowThreadProcessId(hwnd, out uint pidU);
            int pid = (int)pidU;
            if (pid == _cachedForegroundPid) return;
            if (pid <= 4 || pid == _ownPid) return;

            string name = TryGetProcessName(pid);
            if (IgnoredShellProcesses.Contains(name)) return;

            _cachedForegroundPid = pid;
            _cachedForegroundName = name;
        }
        catch { /* ignore */ }
    }

    private static string TryGetProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch
        {
            return $"PID {pid}";
        }
    }

    private static void WriteTraceProperties(nint ptr, int totalSize)
    {
        var props = new EVENT_TRACE_PROPERTIES
        {
            Wnode = new WNODE_HEADER
            {
                BufferSize = (uint)totalSize,
                Flags = WNODE_FLAG_TRACED_GUID,
                ClientContext = 1 // QPC high-resolution timer
            },
            BufferSize = 16,
            MinimumBuffers = 4,
            MaximumBuffers = 16,
            LogFileMode = EVENT_TRACE_REAL_TIME_MODE,
            FlushTimer = 1,
            LoggerNameOffset = (uint)Marshal.SizeOf<EVENT_TRACE_PROPERTIES>()
        };
        Marshal.StructureToPtr(props, ptr, fDeleteOld: false);
    }

    private static void ZeroMemory(nint ptr, int len)
    {
        for (int i = 0; i < len; i++) Marshal.WriteByte(ptr, i, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
