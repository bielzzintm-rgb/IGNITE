using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Nexcore.Benchmark;
using Nexcore.Core.Catalog;
using Nexcore.Core.Migration;
using Nexcore.Core.Operations;
using Nexcore.Core.Settings;
using Nexcore.Desktop.Services;
using Nexcore.Desktop.ViewModels;
using Nexcore.Hardware.Native;
using Nexcore.Hardware.Providers;
using Nexcore.Monitor;
using Nexcore.Recovery;
using Nexcore.Windows.Services;

namespace Nexcore.Desktop;

public partial class App : Application
{
    [DllImport("psapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(nint hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDefaultDllDirectories(uint directoryFlags);

    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;
    private static readonly System.Text.Json.JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    private ServiceProvider? _serviceProvider;
    private AppThemeMode _userPreferredTheme = AppThemeMode.Purple;
    private bool _osHighContrastOverrideActive;
    private bool _isExplicitExit;
    private HudOverlayWindow? _hudWindow;
    private volatile bool _hudVisible;

    public bool IsOsHighContrastOverrideActive => _osHighContrastOverrideActive;
    public AppThemeMode EffectiveTheme { get; private set; } = AppThemeMode.Purple;
    public bool IsHudVisible => _hudVisible;

    protected override void OnStartup(StartupEventArgs e)
    {
        // C-03 hardening: lock default DLL search path to System32 immediately
        try { _ = SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32); } catch { /* ignore */ }
        base.OnStartup(e);

        // AC46 / AC97: Atomic, idempotent migration using official SQLite Online Backup API (DEC-004)
        try
        {
            BrandMigrationService.EnsureMigrated(
                sqliteOnlineBackupHandler: RecoveryJournalStore.BackupSqliteDatabase);
        }
        catch { /* Non-fatal: startup proceeds cleanly */ }

        var services = new ServiceCollection();
        services.AddSingleton<LocalSettingsStore>();
        services.AddSingleton<SoundFeedbackService>();
        services.AddSingleton<BrokerHealthClient>();
        services.AddSingleton<SystemInventoryProvider>();
        services.AddSingleton<NativeCpuTopologyReader>();
        services.AddSingleton<HardwareMetricsProvider>();
        services.AddSingleton<ProcessMonitorProvider>();
        services.AddSingleton<AdaptiveMonitorService>();
        services.AddSingleton<WorkloadBalanceAnalyzer>();
        services.AddSingleton<RecoveryJournalStore>();
        services.AddSingleton<PowerPlanService>();
        services.AddSingleton<TuningCenterService>();
        services.AddSingleton<DriverCenterService>();
        services.AddSingleton<DebloatChecklistService>();
        services.AddSingleton<StartupInventoryService>();
        services.AddSingleton<ServiceInventoryService>();
        services.AddSingleton<PrivacyAndRegistryService>();
        services.AddSingleton<StorageCleanupService>();
        services.AddSingleton<AppInventoryService>();
        services.AddSingleton<LatencyAndDiagnosticsService>();
        services.AddSingleton<GamingProfileService>();
        services.AddSingleton<BenchmarkSessionService>();
        services.AddSingleton<WorkloadRulesService>();
        services.AddSingleton<ActionExecutionService>();
        services.AddSingleton<SessionAgentService>();
        services.AddSingleton<PresentMonLiveCaptureService>();
        services.AddSingleton<AdvancedDiagnosticsService>();
        services.AddSingleton<AppUpdaterService>();
        services.AddSingleton<GuidedOptimizationOrchestrator>();
        // IGNITE 5.1 Saúde do PC Services (F26-F30) — wired with shared MaintenanceQueueService & ClamAvEngineService
        services.AddSingleton<SecurityCenterProbeService>();
        services.AddSingleton<MaintenanceQueueService>();
        services.AddSingleton(sp => new ClamAvEngineService(queue: sp.GetRequiredService<MaintenanceQueueService>()));
        services.AddSingleton(sp => new QuarantineVaultService(
            sp.GetRequiredService<RecoveryJournalStore>(),
            engine: sp.GetRequiredService<ClamAvEngineService>(),
            queue: sp.GetRequiredService<MaintenanceQueueService>()));
        services.AddSingleton<WindowsRepairService>();
        services.AddSingleton<StorageDiagnosticsService>();
        services.AddSingleton<SelectiveCleanupService>();
        services.AddSingleton<PostInfectionRecoveryService>();
        // IGNITE 5.5 / 6.0.1 Services (Orchestrator, FunctionHelp, Native CPU Boost with B06 thermal gate, Independent Drivers, Rede/DNS, Game Library, B08 Single Service Policy)
        services.AddSingleton<OperationOrchestrator>();
        services.AddSingleton(_ => FunctionHelpCatalog.LoadFromCatalogOrFallback());
        services.AddSingleton(_ => ServiceSelectionPolicyCatalog.LoadFromCatalogOrFailClosed());
        services.AddSingleton(sp => new NativeCpuBoostService(
            sp.GetRequiredService<RecoveryJournalStore>(),
            thermalProvider: () =>
            {
                // B06 fix: NEVER fabricate thermal health from WHEA/PowrProf!
                // Without an official user-mode CPU/platform thermal sensor (no WinRing0 kernel driver allowed),
                // report honest Unavailable so MaximumAc remains safely fail-closed.
                return ThermalTelemetryReading.Unavailable("Sem sensor térmico CPU/plataforma oficial user-mode (driver de kernel proibido).");
            }));
        services.AddSingleton(sp => new IndependentDriverCatalogService(journal: sp.GetRequiredService<RecoveryJournalStore>()));
        services.AddSingleton<NetworkDnsService>();
        services.AddSingleton<GameLibraryService>();
        services.AddSingleton(sp => new OptionalServicesDebloatService(
            sp.GetRequiredService<RecoveryJournalStore>(),
            sp.GetRequiredService<ServiceSelectionPolicyCatalog>()));
        // IGNITE 6.0 Services (Plain Language + 30 Service Hints, System Energy / Hibernation / SvcHost Read-Only)
        services.AddSingleton(_ => PlainLanguageAndHintsCatalog.LoadFromCatalogOrFallback());
        services.AddSingleton<SystemEnergyAndHostService>();
        services.AddSingleton<SystemTrayService>();
        services.AddSingleton<GlobalHotkeyService>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        _serviceProvider = services.BuildServiceProvider();

        bool smokeTest = e.Args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase);
        bool renderAudit = e.Args.Contains("--render-audit", StringComparer.OrdinalIgnoreCase);
        bool idleBench = e.Args.Contains("--idle-bench", StringComparer.OrdinalIgnoreCase);
        bool compatAudit = e.Args.Contains("--compat-audit", StringComparer.OrdinalIgnoreCase);
        bool stressOptimize100 = e.Args.Contains("--stress-optimize-100", StringComparer.OrdinalIgnoreCase);
        bool startInTray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase) ||
                           e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        bool automatedMode = smokeTest || renderAudit || idleBench || compatAudit || stressOptimize100;

        // Per-SID single-instance enforcement (AC77) in interactive mode
        var sessionAgent = _serviceProvider.GetRequiredService<SessionAgentService>();
        if (!automatedMode && !sessionAgent.TryAcquireSingleInstance())
        {
            Shutdown(0);
            return;
        }

        var settingsStore = _serviceProvider.GetRequiredService<LocalSettingsStore>();
        var settings = settingsStore.Load();
        _userPreferredTheme = settings.Theme;
        ApplyTheme(_userPreferredTheme);

        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        // Show lightweight SplashWindow only on normal interactive startup when animations enabled and not OS High Contrast / --tray (AC108)
        SplashWindow? splash = null;
        if (!automatedMode && !startInTray && settings.SplashAnimationEnabled &&
            settings.Animations != AnimationPreference.Reduced && !SystemParameters.HighContrast)
        {
            splash = new SplashWindow();
            splash.Show();
        }

        var window = _serviceProvider.GetRequiredService<MainWindow>();
        var vm = _serviceProvider.GetRequiredService<MainViewModel>();
        var tray = _serviceProvider.GetRequiredService<SystemTrayService>();
        var hotkey = _serviceProvider.GetRequiredService<GlobalHotkeyService>();
        var monitor = _serviceProvider.GetRequiredService<AdaptiveMonitorService>();

        MainWindow = window;

        // Wire background agent tray & minimize-to-tray behavior (F23)
        if (!automatedMode)
        {
            tray.Initialize("IGNITE 6.0.2 • Monitoramento ativo");
            tray.OpenRequested += (_, _) => Dispatcher.BeginInvoke(RestoreMainWindow);
            tray.ToggleHudRequested += (_, _) => Dispatcher.BeginInvoke(() => ToggleHudOverlay(vm));
            tray.TogglePauseRequested += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                vm.ToggleAgentPauseCommand.Execute(null);
                tray.UpdateStatus(
                    sessionAgent.IsPaused ? "IGNITE 6.0.2 • Pausado" : "IGNITE 6.0.2 • Monitoramento ativo",
                    sessionAgent.IsPaused, IsHudVisible);
            });
            tray.ExitRequested += (_, _) => Dispatcher.BeginInvoke(ExitApplicationCleanly);
            tray.SystemResumed += (_, _) =>
            {
                monitor.NotifyPowerResume();
                sessionAgent.NotifySystemResumed();
            };

            _ = hotkey.TryRegisterHudHotkey();
            hotkey.HudHotkeyPressed += (_, _) => Dispatcher.BeginInvoke(() => ToggleHudOverlay(vm));

            window.Closing += (_, args) =>
            {
                if (!_isExplicitExit && vm.BackgroundAgentEnabled && vm.MinimizeToTrayOnClose)
                {
                    args.Cancel = true;
                    window.Hide();
                    monitor.SetBackgroundMode(true);
                    TrimWorkingSetSafe();
                }
            };
        }

        if (startInTray)
        {
            // Silent tray startup: never steal focus, trim RAM immediately
            monitor.SetBackgroundMode(true);
            window.ShowInTaskbar = true;
            TrimWorkingSetSafe();
        }
        else
        {
            window.Show();
            if (splash is not null)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(550);
                    await Dispatcher.InvokeAsync(async () => await splash.FadeOutAndCloseAsync());
                });
            }
        }

        // Feed live HUD updates from BOTH telemetry AND live ETW/PresentMon FPS events (zero lag!)
        monitor.FrameUpdated += (_, frame) =>
        {
            if (_hudVisible)
            {
                Dispatcher.BeginInvoke(() => PushHudUpdate(vm, frame));
            }
        };

        var presentMonLive = _serviceProvider.GetRequiredService<PresentMonLiveCaptureService>();
        presentMonLive.SnapshotUpdated += (_, _) =>
        {
            if (_hudVisible)
            {
                Dispatcher.BeginInvoke(() => PushHudUpdate(vm, monitor.LatestFrame));
            }
        };

        string? renderDir = renderAudit ? Path.Combine(AppContext.BaseDirectory, "render_audit") : null;
        if (stressOptimize100)
        {
            string outPath = Path.Combine(AppContext.BaseDirectory, "stress_optimize_100.json");
            int idx = Array.FindIndex(e.Args, a => a.Equals("--stress-out", StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && idx + 1 < e.Args.Length && !string.IsNullOrWhiteSpace(e.Args[idx + 1]))
            {
                outPath = e.Args[idx + 1];
            }
            _ = RunOptimizeStress100Async(window, vm, outPath);
        }
        else if (compatAudit)
        {
            string outPath = Path.Combine(AppContext.BaseDirectory, "compat_audit_report.json");
            int idx = Array.FindIndex(e.Args, a => a.Equals("--compat-out", StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && idx + 1 < e.Args.Length && !string.IsNullOrWhiteSpace(e.Args[idx + 1]))
            {
                outPath = e.Args[idx + 1];
            }
            _ = RunCompatibilityAuditAsync(window, vm, monitor, outPath);
        }
        else if (renderAudit && !string.IsNullOrWhiteSpace(renderDir))
        {
            _ = RunRenderAuditAsync(window, vm, renderDir);
        }
        else if (idleBench)
        {
            _ = RunIdleBenchAsync(window, monitor);
        }
        else if (smokeTest)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(2400);
                Dispatcher.Invoke(ExitApplicationCleanly);
            });
        }
    }

    public void RestoreMainWindow()
    {
        if (MainWindow is null) return;
        _serviceProvider?.GetService<AdaptiveMonitorService>()?.SetBackgroundMode(false);
        MainWindow.Show();
        if (MainWindow.WindowState == WindowState.Minimized)
        {
            MainWindow.WindowState = WindowState.Normal;
        }
        MainWindow.Activate();
    }

    public bool ToggleHudOverlay(MainViewModel vm)
    {
        if (_hudWindow is null)
        {
            _hudWindow = new HudOverlayWindow();
            // L-01 fix: reset reference cleanly if user closes unlocked HUD via Alt+F4
            _hudWindow.Closed += (_, _) =>
            {
                _hudWindow = null;
                _hudVisible = false;
                vm.NotifyHudVisibilityChanged(false);
            };
            _hudWindow.SetClickThrough(vm.HudClickThrough);
        }

        if (_hudWindow.IsVisible)
        {
            _hudWindow.Hide();
            _hudVisible = false;
            vm.OnHudClosedStopAutoCaptureIfNeeded();
        }
        else
        {
            vm.EnsureLiveFpsCaptureStartedForHud();
            _hudWindow.SetClickThrough(vm.HudClickThrough);
            PushHudUpdate(vm, _serviceProvider?.GetService<AdaptiveMonitorService>()?.LatestFrame);
            _hudWindow.Show();
            _hudVisible = true;
        }

        vm.NotifyHudVisibilityChanged(_hudVisible);
        _serviceProvider?.GetService<SystemTrayService>()?.UpdateStatus(
            vm.IsAgentPaused ? "IGNITE 6.0.2 • Pausado" : "IGNITE 6.0.2 • Monitoramento ativo",
            vm.IsAgentPaused, _hudVisible);
        return _hudVisible;
    }

    public void SetHudClickThrough(bool clickThrough)
    {
        _hudWindow?.SetClickThrough(clickThrough);
    }

    private void PushHudUpdate(MainViewModel vm, TelemetryFrame? frame)
    {
        if (_hudWindow is null) return;
        string cpu = frame?.Cpu.UsagePercent.HasValidValue == true ? $"{frame.Cpu.UsagePercent.Value:F0}%" : "N/D";
        var g0 = frame is not null && frame.Gpus.Count > 0 ? frame.Gpus[0] : null;
        string gpu = g0?.Utilization3DPercent.HasValidValue == true ? $"{g0.Utilization3DPercent.Value:F0}%" : "N/D";
        string temp = g0?.TemperatureCelsius.HasValidValue == true ? $"{g0.TemperatureCelsius.Value:F0}°C" : "N/D";
        string ram = frame?.Memory.UsagePercent.HasValidValue == true ? $"{frame.Memory.UsagePercent.Value:F0}%" : "N/D";

        _hudWindow.UpdateMetrics(
            vm.LiveFpsDisplay,
            vm.LiveOnePercentLowDisplay,
            vm.LiveP99Display,
            cpu, gpu, temp, ram,
            vm.LiveFpsIsPreliminary,
            vm.HudFooterNoteText);
    }

    public void ExitApplicationCleanly()
    {
        _isExplicitExit = true;
        try { _hudWindow?.Close(); _hudWindow = null; } catch { }
        try { _serviceProvider?.GetService<PresentMonLiveCaptureService>()?.StopCapture(); } catch { }
        try { _serviceProvider?.GetService<WorkloadRulesService>()?.RestoreAllRules(); } catch { }
        try { _serviceProvider?.GetService<AdaptiveMonitorService>()?.Stop(); } catch { }
        try { MainWindow?.Close(); } catch { }
        Shutdown(0);
    }

    public static void TrimWorkingSetSafe()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            _ = EmptyWorkingSet(proc.Handle);
        }
        catch { /* best-effort memory trim */ }
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            var disp = Dispatcher;
            if (disp is null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            disp.BeginInvoke(() =>
            {
                ApplyTheme(_userPreferredTheme);
                var vm = _serviceProvider?.GetService<MainViewModel>();
                vm?.NotifyOsHighContrastChanged(SystemParameters.HighContrast);
            });
        }
    }

    public void ApplyTheme(AppThemeMode mode, bool allowBypassOsHighContrast = false)
    {
        _userPreferredTheme = mode;
        bool osHc = SystemParameters.HighContrast;
        _osHighContrastOverrideActive = osHc && !allowBypassOsHighContrast;

        var effective = _osHighContrastOverrideActive ? AppThemeMode.Contrast : mode;
        EffectiveTheme = effective;

        string uri = effective switch
        {
            AppThemeMode.Dark => "Themes/DarkTheme.xaml",
            AppThemeMode.Light => "Themes/LightTheme.xaml",
            AppThemeMode.Contrast => "Themes/ContrastTheme.xaml",
            _ => "Themes/PurpleTheme.xaml"
        };

        var merged = Resources.MergedDictionaries;
        if (merged.Count > 0)
        {
            merged[0] = new ResourceDictionary { Source = new Uri(uri, UriKind.Relative) };
        }
    }

    private async Task RunCompatibilityAuditAsync(MainWindow window, MainViewModel vm, AdaptiveMonitorService monitor, string outputJsonPath)
    {
        int exitCode = 0;
        try
        {
            await Task.Delay(1800);
            monitor.CaptureNow(true);
            await Task.Delay(700);

            var sp = _serviceProvider!;
            var invProv = sp.GetRequiredService<SystemInventoryProvider>();
            var inv = invProv.GetInventory(forceRefresh: true);
            var frame = monitor.LatestFrame;

            // Exercise every real read-only subsystem and verify graceful degradation on VMs / missing sensors
            var driversOffline = sp.GetRequiredService<DriverCenterService>().InspectOffline();
            var indDrivers = await sp.GetRequiredService<IndependentDriverCatalogService>()
                .RunDefaultIndependentScanAsync(driversOffline.AllPresentDevices, inv.OsBuild, "win-x64");
            var servicesSnap = sp.GetRequiredService<OptionalServicesDebloatService>().InspectFullServicesInventory(sp.GetRequiredService<PlainLanguageAndHintsCatalog>());
            var cpuBoostSvc = sp.GetRequiredService<NativeCpuBoostService>();
            var cpuCap = cpuBoostSvc.InspectCapabilities();
            var powerSchemes = cpuBoostSvc.EnumerateAllPowerSchemes();
            var sysEnergy = sp.GetRequiredService<SystemEnergyAndHostService>();
            var svchost = sysEnergy.InspectSvcHostGrouping();
            var hiber = sysEnergy.InspectHibernation();
            var storageDiag = sp.GetRequiredService<StorageDiagnosticsService>().InspectStorageHealth();
            var netAdapters = sp.GetRequiredService<NetworkDnsService>().InspectAdapters();
            var secProbe = sp.GetRequiredService<SecurityCenterProbeService>().InspectSecurityProviders();
            var journalIntegrity = sp.GetRequiredService<RecoveryJournalStore>().CheckIntegrity();

            bool hasThermal = frame?.Gpus.Any(g => g.TemperatureCelsius.HasValidValue) == true;
            bool hasSsd = storageDiag.PhysicalDisks.Any(d => d.MediaType.Contains("SSD", StringComparison.OrdinalIgnoreCase) || d.BusType.Contains("NVMe", StringComparison.OrdinalIgnoreCase));
            var compatReport = invProv.BuildCompatibilityReport(frame?.Gpus, hasThermal, hasSsd, cpuCap.ManagedByPolicy);

            // Navigate to F16 Compatibility screen to confirm live WPF rendering works cleanly
            await Dispatcher.InvokeAsync(() =>
            {
                vm.SelectScreenCommand.Execute("F16");
                window.UpdateLayout();
            });
            await Task.Delay(350);

            var payload = new
            {
                app_version = "6.0.2-dev",
                captured_utc = DateTimeOffset.UtcNow.ToString("O"),
                os = new
                {
                    caption = inv.OsCaption,
                    edition = inv.OsEdition,
                    build = inv.OsBuild,
                    display_version = inv.DisplayVersion,
                    architecture = inv.Architecture,
                    is_server = inv.IsServer,
                    is_wine = inv.IsWine,
                    is_vm = inv.IsVirtualMachine,
                    is_windows_sandbox = inv.IsWindowsSandbox,
                    hvci_enabled = inv.HvciEnabled,
                    has_battery = inv.HasBattery,
                    is_on_battery = inv.IsOnBattery,
                    dpi_scale_percent = inv.DpiScalePercent,
                    monitor_count = inv.MonitorCount,
                    platform_tier = compatReport.Tier.ToString(),
                    write_allowed = compatReport.IsWriteAllowedOnPlatform
                },
                hardware = new
                {
                    cpu_name = inv.CpuName,
                    physical_cores = inv.PhysicalCores,
                    logical_processors = inv.LogicalProcessors,
                    processor_groups = inv.ProcessorGroupCount,
                    total_ram_gb = inv.TotalRamGb,
                    gpu_count = frame?.Gpus.Count ?? 0,
                    gpu_names = frame?.Gpus.Select(g => g.Name).ToArray() ?? [],
                    cpu_usage_valid = frame?.Cpu.UsagePercent.HasValidValue ?? false,
                    ram_usage_valid = frame?.Memory.UsagePercent.HasValidValue ?? false,
                    thermal_sensor_available = hasThermal
                },
                subsystems = new
                {
                    pnp_devices_offline = driversOffline.AllPresentDevices.Count,
                    missing_drivers_code28 = driversOffline.MissingOrUnconfiguredDevices.Count,
                    independent_driver_wua_invocations = indDrivers.WuaInvocationsDuringScan,
                    scm_services_total = servicesSnap.TotalCount,
                    scm_services_protected = servicesSnap.ProtectedCount,
                    scm_services_already_adjusted = servicesSnap.AlreadyAdjustedCount,
                    power_schemes_count = powerSchemes.Count,
                    svchost_write_allowed = svchost.WriteAllowedInProduction,
                    svchost_live_count = svchost.LiveSvcHostCount,
                    hibernate_enabled = hiber.IsHibernateEnabled,
                    physical_disks_count = storageDiag.PhysicalDisks.Count,
                    volumes_count = storageDiag.Volumes.Count,
                    network_adapters_count = netAdapters.Count,
                    security_probe_defender_state = secProbe.Defender.StatusLabel,
                    journal_healthy = journalIntegrity.IsHealthy
                },
                compatibility_matrix = new
                {
                    supported_count = compatReport.SupportedCount,
                    readonly_or_degraded_count = compatReport.ReadOnlyOrDegradedCount,
                    blocked_or_unsupported_count = compatReport.BlockedOrUnsupportedCount,
                    degradation_notes = compatReport.DegradationNotes,
                    features = compatReport.Features.Select(f => new
                    {
                        id = f.FeatureId,
                        module = f.ModuleName,
                        status = f.Status.ToString(),
                        label = f.StatusLabelPtBr,
                        can_mutate = f.CanMutate,
                        reason = f.Reason
                    }).ToArray()
                },
                all_probes_succeeded = true
            };

            string? dir = Path.GetDirectoryName(outputJsonPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outputJsonPath, System.Text.Json.JsonSerializer.Serialize(payload, IndentedJsonOptions));
        }
        catch (Exception ex)
        {
            exitCode = 2;
            try
            {
                string? dir = Path.GetDirectoryName(outputJsonPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outputJsonPath, System.Text.Json.JsonSerializer.Serialize(new { all_probes_succeeded = false, error = ex.ToString() }));
            }
            catch { /* ignore */ }
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _isExplicitExit = true;
                Shutdown(exitCode);
            });
        }
    }

    private static async Task RunIdleBenchAsync(MainWindow window, AdaptiveMonitorService monitor)
    {
        try
        {
            await Task.Delay(4000);
            TrimWorkingSetSafe();
            await Task.Delay(1000);

            using var cur = System.Diagnostics.Process.GetCurrentProcess();
            double cpu0 = cur.TotalProcessorTime.TotalMilliseconds;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(15000);
            cur.Refresh();
            sw.Stop();
            double cpu1 = cur.TotalProcessorTime.TotalMilliseconds;
            double uiCpuPct = (cpu1 - cpu0) / (sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100.0;
            double uiWsMb = cur.WorkingSet64 / (1024.0 * 1024.0);
            double uiPrivMb = cur.PrivateMemorySize64 / (1024.0 * 1024.0);

            // Also measure background tray mode (hidden window + background cadence + working set trim)
            await window.Dispatcher.InvokeAsync(() =>
            {
                window.Hide();
                monitor.SetBackgroundMode(true);
                TrimWorkingSetSafe();
            });
            await Task.Delay(1500);
            cur.Refresh();
            double bgCpu0 = cur.TotalProcessorTime.TotalMilliseconds;
            var bgSw = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(10000);
            cur.Refresh();
            bgSw.Stop();
            double bgCpu1 = cur.TotalProcessorTime.TotalMilliseconds;
            double bgCpuPct = (bgCpu1 - bgCpu0) / (bgSw.Elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100.0;
            double bgWsMb = cur.WorkingSet64 / (1024.0 * 1024.0);
            double bgPrivMb = cur.PrivateMemorySize64 / (1024.0 * 1024.0);

            var diag = monitor.GetDiagnostics();
            string report =
                $"IGNITE_6.0_UI_IDLE_15s | CPU={uiCpuPct:F2}% | WorkingSet={uiWsMb:F1} MB | Private={uiPrivMb:F1} MB | Threads={cur.Threads.Count} | Handles={cur.HandleCount} | AgeP95={diag.P95AgeMs?.ToString("F1") ?? "N/D"} ms | RenderP95={diag.P95RenderMs?.ToString("F1") ?? "N/D"} ms | Drops={diag.DroppedCount}\n" +
                $"IGNITE_6.0_TRAY_BG_10s | CPU={bgCpuPct:F2}% | WorkingSet={bgWsMb:F1} MB | Private={bgPrivMb:F1} MB | Threads={cur.Threads.Count} | Handles={cur.HandleCount}";
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "idle_bench.txt"), report);
        }
        finally
        {
            await window.Dispatcher.InvokeAsync(() => ((App)Current).ExitApplicationCleanly());
        }
    }

    private async Task RunRenderAuditAsync(MainWindow window, MainViewModel vm, string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            await Task.Delay(3000);

            async Task CaptureAsync(string filename)
            {
                await Task.Delay(450);
                await window.Dispatcher.InvokeAsync(() =>
                {
                    window.UpdateLayout();
                    int w = Math.Max(1, (int)Math.Round(window.ActualWidth));
                    int h = Math.Max(1, (int)Math.Round(window.ActualHeight));
                    var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(window);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(rtb));
                    using var fs = File.Create(Path.Combine(outDir, filename));
                    encoder.Save(fs);
                });
            }

            // 1. Home across all 4 themes (after PDH + process warmup so live Disk Active, GPU temp & processes render!)
            await Task.Delay(1800);
            await window.Dispatcher.InvokeAsync(() => ApplyTheme(AppThemeMode.Purple, true));
            await CaptureAsync("ignite60_01_home_purple.png");
            await window.Dispatcher.InvokeAsync(() => ApplyTheme(AppThemeMode.Dark, true));
            await CaptureAsync("ignite60_02_home_dark.png");
            await window.Dispatcher.InvokeAsync(() => ApplyTheme(AppThemeMode.Light, true));
            await CaptureAsync("ignite60_03_home_light.png");
            await window.Dispatcher.InvokeAsync(() => ApplyTheme(AppThemeMode.Contrast, true));
            await CaptureAsync("ignite60_04_home_contrast.png");

            await window.Dispatcher.InvokeAsync(() => ApplyTheme(AppThemeMode.Purple, true));

            // 2. All IGNITE 6.0 + 5.5 + 5.1.1 + 5.1 + 4.0 key screens (including F25 GitHub Releases + F16 System Energy/SvcHost)
            string[] screens = ["F20", "DR06", "F19", "F31_DNS", "F31_DIAG", "F32", "F07", "F16", "F24", "F21", "F22", "F25", "F26", "F27", "F28", "F29", "F17", "F18"];
            int idx = 5;
            foreach (string sid in screens)
            {
                await window.Dispatcher.InvokeAsync(() => vm.SelectScreenCommand.Execute(sid));
                await Task.Delay(650);
                await CaptureAsync($"ignite60_{idx:D2}_{sid.ToLowerInvariant()}.png");
                idx++;
            }

            // 3. Responsive Compact Viewport Capture at 900x700 DIP on Debloat > Serviços (AC226-AC227, assets_60/02_debloat_compacto.png)
            await window.Dispatcher.InvokeAsync(() =>
            {
                vm.SelectScreenCommand.Execute("F07");
                window.Width = 900;
                window.Height = 700;
            });
            await Task.Delay(700);
            await CaptureAsync($"ignite60_{idx:D2}_f07_compact_900x700.png");
        }
        finally
        {
            await window.Dispatcher.InvokeAsync(ExitApplicationCleanly);
        }
    }

    /// <summary>
    /// IGNITE 6.0.1 (B01/B02, Q03-01, Q05-03, Q07-04): Live WPF STA 100-cycle stress test of "Otimizar agora".
    /// Runs preview+execute, preview+cancel, preview+close, and rapid double-click reentrancy cycles on the live UI,
    /// recording real feedback latency (p50/p95/max <= 100ms), zero crashes, zero stuck loaders, zero duplicate runs.
    /// </summary>
    private static async Task RunOptimizeStress100Async(MainWindow window, MainViewModel vm, string outPath)
    {
        var startedUtc = DateTimeOffset.UtcNow;
        var previewLatencies = new List<double>(100);
        var execLatencies = new List<double>(100);
        int passedCycles = 0;
        int failedCycles = 0;
        int executedCycles = 0;
        int cancelledPreviewCycles = 0;
        int cancelledExecCycles = 0;
        int closedPreviewCycles = 0;
        int reentrancyBlockedCount = 0;
        var failures = new List<string>();
        long startWorkingSetBytes = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;

        try
        {
            await Task.Delay(1200);
            for (int i = 1; i <= 100; i++)
            {
                // P2-1 fix: cover ALL 4 distinct live paths across 100 cycles (70 full exec, 10 OP01 cancel, 10 OP02 mid-exec cancel, 10 preview close, 25 double-click reentrancy!)
                bool cancelPreview = i % 10 == 0;       // 10 cycles: OP01 mid-discovery cancel
                bool cancelExec = i % 10 == 5;          // 10 cycles: OP02 mid-execution cancel
                bool closePreviewOnly = i % 10 == 8;    // 10 cycles: OP01 preview -> user close
                bool executePlan = !cancelPreview && !closePreviewOnly;
                bool cancelMidway = cancelPreview || cancelExec;
                bool doubleClick = i % 4 == 0;          // 25 double-click reentrancy checks

                var result = await await window.Dispatcher.InvokeAsync(() =>
                    vm.RunRealOptimizeStressCycleAsync(executePlan, cancelMidway, doubleClick));

                if (result.PreviewFeedbackMs >= 0) previewLatencies.Add(result.PreviewFeedbackMs);
                if (executePlan && !cancelMidway && result.ExecuteFeedbackMs >= 0) execLatencies.Add(result.ExecuteFeedbackMs);
                if (doubleClick && result.ReentrancyBlocked) reentrancyBlockedCount++;
                if (executePlan && !cancelMidway && result.Ok) executedCycles++;
                if (cancelPreview && result.Ok) cancelledPreviewCycles++;
                if (cancelExec && result.Ok) cancelledExecCycles++;
                if (closePreviewOnly && result.Ok) closedPreviewCycles++;

                if (result.Ok)
                {
                    passedCycles++;
                }
                else
                {
                    failedCycles++;
                    failures.Add($"cycle={i}: {result.TerminalNote}");
                }
            }
        }
        catch (Exception ex)
        {
            failedCycles++;
            failures.Add($"fatal={ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try
            {
                static double Percentile(List<double> values, double p)
                {
                    if (values.Count == 0) return 0;
                    var sorted = values.OrderBy(v => v).ToList();
                    int idx = Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1);
                    return Math.Round(sorted[idx], 3);
                }

                long endWorkingSetBytes = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                var payload = new
                {
                    schema = "ignite.stress.optimize.100.v1",
                    app_version = "6.0.2-dev",
                    started_utc = startedUtc,
                    finished_utc = DateTimeOffset.UtcNow,
                    machine_os = Environment.OSVersion.VersionString,
                    total_cycles = 100,
                    passed_cycles = passedCycles,
                    failed_cycles = failedCycles,
                    executed_cycles = executedCycles,
                    cancelled_preview_cycles = cancelledPreviewCycles,
                    cancelled_exec_cycles = cancelledExecCycles,
                    closed_preview_cycles = closedPreviewCycles,
                    reentrancy_double_clicks_tested = 25,
                    reentrancy_blocked_count = reentrancyBlockedCount,
                    preview_feedback_latency_ms = new
                    {
                        samples = previewLatencies.Count,
                        p50 = Percentile(previewLatencies, 0.50),
                        p95 = Percentile(previewLatencies, 0.95),
                        max = previewLatencies.Count > 0 ? Math.Round(previewLatencies.Max(), 3) : 0
                    },
                    execute_feedback_latency_ms = new
                    {
                        samples = execLatencies.Count,
                        p50 = Percentile(execLatencies, 0.50),
                        p95 = Percentile(execLatencies, 0.95),
                        max = execLatencies.Count > 0 ? Math.Round(execLatencies.Max(), 3) : 0
                    },
                    start_working_set_mb = Math.Round(startWorkingSetBytes / (1024.0 * 1024.0), 2),
                    end_working_set_mb = Math.Round(endWorkingSetBytes / (1024.0 * 1024.0), 2),
                    failures
                };

                string? dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                await File.WriteAllTextAsync(outPath, System.Text.Json.JsonSerializer.Serialize(payload, IndentedJsonOptions));
            }
            catch { /* ensure clean shutdown */ }

            int exitCode = failedCycles == 0 && passedCycles == 100 ? 0 : 1;
            await window.Dispatcher.InvokeAsync(() =>
            {
                ((App)Current)._isExplicitExit = true;
                try { ((App)Current)._serviceProvider?.GetService<AdaptiveMonitorService>()?.Stop(); } catch { }
                try { window.Close(); } catch { }
                Current.Shutdown(exitCode);
            });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        try { _serviceProvider?.GetService<GlobalHotkeyService>()?.Dispose(); } catch { }
        try { _serviceProvider?.GetService<SystemTrayService>()?.Dispose(); } catch { }
        try { _serviceProvider?.GetService<PresentMonLiveCaptureService>()?.Dispose(); } catch { }
        try { _serviceProvider?.GetService<WorkloadRulesService>()?.RestoreAllRules(); } catch { }
        try { _serviceProvider?.GetService<AdaptiveMonitorService>()?.Stop(); } catch { }
        try { _serviceProvider?.Dispose(); } catch { }
        base.OnExit(e);
    }
}
