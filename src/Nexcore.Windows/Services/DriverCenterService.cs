using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Nexcore.Core.Contracts;

namespace Nexcore.Windows.Services;

public sealed record DriverDeviceInfo(
    string InstanceId,
    string DisplayName,
    string DeviceClass,
    string Manufacturer,
    string HardwareId,
    string InstalledVersion,
    string InstalledDate,
    string DriverProvider,
    bool IsPresent,
    bool StatusValid,
    bool HasProblem,
    uint? ProblemCode,
    DriverClassification Classification,
    DriverOfferState OfferState,
    string OfferSummary,
    string ClassificationLabel)
{
    public string ProblemDisplay => Classification switch
    {
        DriverClassification.MissingDriver => "28 • sem driver",
        DriverClassification.NotConfigured => "1 • não configurado",
        DriverClassification.DeviceProblem => $"{ProblemCode} • problema PnP",
        DriverClassification.NoProblemReported => "Sem problema reportado",
        DriverClassification.NotPresent => "Ausente (não conectado)",
        _ => "N/D"
    };

    public string OfferDisplay => OfferState switch
    {
        DriverOfferState.NotScanned => "A consultar",
        DriverOfferState.OfferAvailable => "Disponível",
        DriverOfferState.NoOfferFromCurrentSource => "Sem oferta",
        DriverOfferState.Ambiguous => "Ambígua (revisar)",
        DriverOfferState.Managed => "Gerenciado (política)",
        DriverOfferState.Blocked => "Bloqueado",
        DriverOfferState.Offline => "Offline",
        _ => "N/D"
    };
}

public sealed record DriverUpdateOffer(
    string Title,
    string DriverClass,
    string DriverManufacturer,
    string DriverModel,
    string HardwareId,
    string SourceName,
    bool IsVerifiedMatch,
    string PolicyNote);

public sealed record DriverHistoryEntry(
    DateTimeOffset TimestampUtc,
    string EventType,
    string Target,
    string Summary);

public sealed record DriverCenterSnapshot(
    IReadOnlyList<DriverDeviceInfo> AllPresentDevices,
    IReadOnlyList<DriverDeviceInfo> MissingOrUnconfiguredDevices,
    IReadOnlyList<DriverDeviceInfo> ProblemDevices,
    IReadOnlyList<DriverUpdateOffer> WuaOffers,
    IReadOnlyList<DriverHistoryEntry> History,
    DriverOfferState GlobalWuaState,
    string WuaStatusMessage,
    DateTimeOffset CapturedUtc);

/// <summary>
/// Native Win32 SetupAPI + CfgMgr32 PnP driver diagnostic engine (F19, DR02-DR05, AC50, AC66-AC67).
/// Detects missing drivers (CM_PROB 28) and unconfigured devices (CM_PROB 1) 100% offline.
/// Separately supports explicit, read-only Windows Update Agent (WUA) driver offer queries;
/// never downloads, forces, or bulk-installs drivers automatically (approved_install_actions = []).
/// </summary>
public sealed class DriverCenterService
{
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;
    private const uint DnHasProblem = 0x00000400;

    private const uint SpdrpDeviceDesc = 0x00000000;
    private const uint SpdrpHardwareId = 0x00000001;
    private const uint SpdrpCompatibleIds = 0x00000002;
    private const uint SpdrpClass = 0x00000007;
    private const uint SpdrpDriver = 0x00000009;
    private const uint SpdrpMfg = 0x0000000B;
    private const uint SpdrpFriendlyName = 0x0000000C;

    private readonly List<DriverHistoryEntry> _history = [];
    private readonly object _historyLock = new();

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public nint Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SetupDiGetClassDevsW(
        nint classGuid,
        string? enumerator,
        nint hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(
        nint deviceInfoSet,
        uint memberIndex,
        ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(
        nint deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        uint property,
        out uint propertyRegDataType,
        byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        nint deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        [Out] char[]? deviceInstanceId,
        uint deviceInstanceIdSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(
        out uint pulStatus,
        out uint pulProblemNumber,
        uint dnDevInst,
        uint ulFlags);

    /// <summary>
    /// 100% offline PnP inspection using SetupAPI + CfgMgr32 (AC66).
    /// </summary>
    public DriverCenterSnapshot InspectOffline()
    {
        var devices = EnumeratePresentDevices();
        var missing = devices
            .Where(d => d.Classification is DriverClassification.MissingDriver or DriverClassification.NotConfigured)
            .OrderBy(d => d.Classification == DriverClassification.MissingDriver ? 0 : 1)
            .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var problems = devices
            .Where(d => d.Classification == DriverClassification.DeviceProblem)
            .OrderBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        RecordHistory("Diagnóstico offline", "PnP / SetupAPI",
            $"{devices.Count} dispositivos presentes inspecionados: {missing.Count(d => d.Classification == DriverClassification.MissingDriver)} sem driver (28), {missing.Count(d => d.Classification == DriverClassification.NotConfigured)} não configurado(s) (1), {problems.Count} com problema.");

        return new DriverCenterSnapshot(
            devices,
            missing,
            problems,
            [],
            GetHistorySnapshot(),
            DriverOfferState.NotScanned,
            "Consulta offline concluída. Clique em 'Consultar Windows Update' para verificar ofertas oficiais (somente leitura).",
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Explicit, on-demand read-only Windows Update Agent (WUA) driver offer scan (AC67).
    /// Runs entirely off the UI thread; releases COM RCWs; preserves OperationCanceledException.
    /// </summary>
    public async Task<DriverCenterSnapshot> InspectWithWuaOffersAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offline = InspectOffline();

            var offers = new List<DriverUpdateOffer>();
            DriverOfferState globalState;
            string statusMsg;

            object? sessionObj = null;
            object? searcherObj = null;
            object? resultObj = null;
            object? updatesObj = null;
            try
            {
                bool wuaDisabledByPolicy = IsWuaDriverSearchDisabledByPolicy();
                if (wuaDisabledByPolicy)
                {
                    globalState = DriverOfferState.Managed;
                    statusMsg = "Busca de drivers via Windows Update gerenciada/bloqueada por política do Windows (GPO/MDM).";
                }
                else
                {
                    Type? sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                    if (sessionType is null)
                    {
                        globalState = DriverOfferState.Blocked;
                        statusMsg = "Agente Windows Update (WUA) indisponível neste ambiente.";
                    }
                    else
                    {
                        sessionObj = Activator.CreateInstance(sessionType);
                        dynamic? session = sessionObj;
                        searcherObj = session?.CreateUpdateSearcher();
                        dynamic? searcher = searcherObj;
                        if (searcher is null)
                        {
                            globalState = DriverOfferState.Blocked;
                            statusMsg = "Não foi possível inicializar o buscador somente leitura do Windows Update.";
                        }
                        else
                        {
                            searcher.Online = true;
                            resultObj = searcher.Search("IsInstalled=0 and Type='Driver'");
                            dynamic result = resultObj;
                            updatesObj = result.Updates;
                            dynamic updates = updatesObj;
                            int count = (int)updates.Count;
                            for (int i = 0; i < count; i++)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                object? updObj = updates.Item(i);
                                try
                                {
                                    dynamic upd = updObj!;
                                    string title = TryDynamicString(() => (string)upd.Title, "Driver Windows Update");
                                    string drvClass = TryDynamicString(() => (string)upd.DriverClass, "N/D");
                                    string drvMfg = TryDynamicString(() => (string)upd.DriverManufacturer, "N/D");
                                    string drvModel = TryDynamicString(() => (string)upd.DriverModel, title);
                                    string hwId = TryDynamicString(() => (string)upd.DriverHardwareID, "N/D");

                                    offers.Add(new DriverUpdateOffer(
                                        title,
                                        drvClass,
                                        drvMfg,
                                        drvModel,
                                        hwId,
                                        "Windows Update (WUA)",
                                        !string.IsNullOrWhiteSpace(hwId) && hwId != "N/D",
                                        "Somente revisão individual; instalação integrada bloqueada (driver_policy.json: approved_install_actions=[])."));
                                }
                                finally
                                {
                                    ReleaseComSafe(updObj);
                                }
                            }

                            bool allVerified = offers.Count > 0 && offers.All(o => o.IsVerifiedMatch);
                            globalState = IgnitePolicyContracts.ClassifyDriverOffer(
                                online: true,
                                offerCount: offers.Count > 0 ? 1 : 0,
                                verifiedMatch: allVerified,
                                managed: false);

                            statusMsg = offers.Count > 0
                                ? $"{offers.Count} oferta(s) oficial(is) retornada(s) pelo Windows Update (somente leitura; instalação manual recomendada)."
                                : "Nenhuma oferta pendente de driver encontrada no Windows Update no momento.";
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (COMException comEx)
            {
                globalState = DriverOfferState.Offline;
                statusMsg = $"Consulta online ao Windows Update indisponível ou offline (HRESULT 0x{comEx.HResult:X8}). Diagnóstico offline PnP preservado.";
            }
            catch (Exception ex)
            {
                globalState = DriverOfferState.Offline;
                statusMsg = $"Consulta WUA indisponível ({ex.Message}). Diagnóstico offline PnP preservado.";
            }
            finally
            {
                ReleaseComSafe(updatesObj);
                ReleaseComSafe(resultObj);
                ReleaseComSafe(searcherObj);
                ReleaseComSafe(sessionObj);
            }

            // Re-annotate devices checking ALL Hardware IDs and Compatible IDs reported for the device
            var hwSet = offers
                .Where(o => !string.IsNullOrWhiteSpace(o.HardwareId) && o.HardwareId != "N/D")
                .GroupBy(o => o.HardwareId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var updatedAll = offline.AllPresentDevices.Select(d =>
            {
                if (globalState is DriverOfferState.Offline or DriverOfferState.Managed or DriverOfferState.Blocked)
                {
                    return d with { OfferState = globalState, OfferSummary = statusMsg };
                }

                string[] candidateIds = d.HardwareId.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var matched = new List<DriverUpdateOffer>();
                foreach (string cid in candidateIds)
                {
                    if (hwSet.TryGetValue(cid, out var m)) matched.AddRange(m);
                }

                if (matched.Count > 0)
                {
                    var distinct = matched.DistinctBy(m => m.Title).ToList();
                    var state = IgnitePolicyContracts.ClassifyDriverOffer(true, distinct.Count, distinct.All(m => m.IsVerifiedMatch));
                    return d with { OfferState = state, OfferSummary = distinct[0].Title };
                }

                return d with
                {
                    OfferState = DriverOfferState.NoOfferFromCurrentSource,
                    OfferSummary = "Sem oferta correspondente no Windows Update"
                };
            }).ToList();

            var updatedMissing = updatedAll
                .Where(d => d.Classification is DriverClassification.MissingDriver or DriverClassification.NotConfigured)
                .ToList();
            var updatedProblems = updatedAll
                .Where(d => d.Classification == DriverClassification.DeviceProblem)
                .ToList();

            RecordHistory("Consulta WUA (somente leitura)", "Windows Update", statusMsg);

            return new DriverCenterSnapshot(
                updatedAll,
                updatedMissing,
                updatedProblems,
                offers,
                GetHistorySnapshot(),
                globalState,
                statusMsg,
                DateTimeOffset.UtcNow);
        }, cancellationToken);
    }

    public sealed record DriverInstallOutcome(
        bool Succeeded,
        bool VerifiedByReadback,
        bool RebootRequired,
        ActionLifecycleState State,
        string OfferTitle,
        string HardwareId,
        string Summary);

    /// <summary>
    /// Controlled single-item Windows Update Agent (WUA) driver download and installation (F19, AC48-AC52, AC91-AC93).
    /// Strictly fail-closed through Ignite40Contracts.CanInstallDriver:
    /// refuses firmware, boot-critical, force, downgrade, bulk, ambiguous, auto-install, or active game/live.
    /// Executes real IUpdateDownloader + IUpdateInstaller COM calls only when ALL gates pass, then re-reads PnP state.
    /// </summary>
    public Task<DriverInstallOutcome> DownloadAndInstallSelectedOfferAsync(
        DriverUpdateOffer offer,
        DriverInstallEvidence evidence,
        DriverPolicyConfig? policy = null,
        bool userAcceptedEula = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(evidence);
        var effectivePolicy = policy ?? DriverPolicyConfig.DefaultFailClosed;

        if (!userAcceptedEula)
        {
            return Task.FromResult(new DriverInstallOutcome(false, false, false, ActionLifecycleState.AwaitingConfirmation,
                offer.Title, offer.HardwareId, "Aceite explícito do EULA / confirmação individual obrigatório antes da instalação."));
        }

        if (!Ignite40Contracts.CanInstallDriver(evidence, effectivePolicy))
        {
            string reason = !effectivePolicy.ApprovedInstallActions.Contains("drivers.update.selected")
                ? "Instalação integrada de driver bloqueada pela política atual (driver_policy.json: approved_install_actions vazio até homologação por hardware)."
                : evidence.Firmware || evidence.BootCritical || evidence.Force || evidence.Ambiguous || evidence.AutoInstall
                    ? "Bloqueado por segurança: firmware, boot-critical, força, oferta ambígua ou instalação automática não são permitidos."
                    : !evidence.NoGameLive
                        ? "Instalação bloqueada enquanto jogo ou transmissão ativa estiver em execução."
                        : "Pré-requisitos obrigatórios (identidade exata, assinatura, journal, consentimento, homologação) não atendidos.";
            RecordHistory("Instalação de driver bloqueada (gate)", offer.Title, reason);
            return Task.FromResult(new DriverInstallOutcome(false, false, false, ActionLifecycleState.Blocked,
                offer.Title, offer.HardwareId, reason));
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            object? sessionObj = null;
            object? searcherObj = null;
            object? resultObj = null;
            object? updatesObj = null;
            object? singleCollObj = null;
            object? downloaderObj = null;
            object? installerObj = null;

            object? matchedObj = null;
            object? dlResultObj = null;
            object? instResultObj = null;

            try
            {
                var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                var collType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
                if (sessionType is null || collType is null)
                {
                    return new DriverInstallOutcome(false, false, false, ActionLifecycleState.Unavailable,
                        offer.Title, offer.HardwareId, "Windows Update Agent COM indisponível neste sistema.");
                }

                // M-09 fix: require exact non-N/D HardwareId and reject Firmware class explicitly
                if (string.IsNullOrWhiteSpace(offer.HardwareId) || offer.HardwareId == "N/D" ||
                    string.Equals(offer.DriverClass, "Firmware", StringComparison.OrdinalIgnoreCase))
                {
                    return new DriverInstallOutcome(false, false, false, ActionLifecycleState.Blocked,
                        offer.Title, offer.HardwareId, "Oferta rejeitada: Hardware ID exato obrigatório e classe Firmware proibida.");
                }

                sessionObj = Activator.CreateInstance(sessionType);
                if (sessionObj is null)
                {
                    return new DriverInstallOutcome(false, false, false, ActionLifecycleState.Unavailable,
                        offer.Title, offer.HardwareId, "Não foi possível instanciar Microsoft.Update.Session.");
                }

                dynamic session = sessionObj;
                searcherObj = session.CreateUpdateSearcher();
                dynamic searcher = searcherObj!;
                resultObj = searcher.Search("IsInstalled=0 and Type='Driver'");
                dynamic searchResult = resultObj!;
                updatesObj = searchResult.Updates;
                dynamic updates = updatesObj!;

                int count = (int)updates.Count;
                int matchCount = 0;
                for (int i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    object uObj = updates.Item(i);
                    dynamic u = uObj;
                    string title = (string?)u.Title ?? "";
                    string hwId = "";
                    string drvClass = "";
                    try { hwId = (string?)u.DriverHardwareID ?? ""; } catch { /* optional */ }
                    try { drvClass = (string?)u.DriverClass ?? ""; } catch { /* optional */ }

                    bool isMatch = string.Equals(title, offer.Title, StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(hwId, offer.HardwareId, StringComparison.OrdinalIgnoreCase) &&
                                   !string.Equals(drvClass, "Firmware", StringComparison.OrdinalIgnoreCase);

                    if (isMatch)
                    {
                        matchCount++;
                        if (matchedObj is null) matchedObj = uObj;
                        else ReleaseComSafe(uObj);
                    }
                    else
                    {
                        ReleaseComSafe(uObj); // H-16 fix: release every non-matching COM RCW
                    }
                }

                if (matchCount != 1 || matchedObj is null)
                {
                    return new DriverInstallOutcome(false, false, false,
                        matchCount > 1 ? ActionLifecycleState.Blocked : ActionLifecycleState.Unavailable,
                        offer.Title, offer.HardwareId,
                        matchCount > 1
                            ? "Ambiguidade detectada (>1 oferta WUA correspondente); instalação bloqueada."
                            : "Oferta exata não está mais disponível no catálogo WUA atual.");
                }

                dynamic matchedUpdate = matchedObj;
                try
                {
                    bool eulaAccepted = (bool)matchedUpdate.EulaAccepted;
                    if (!eulaAccepted) matchedUpdate.AcceptEula();
                }
                catch { /* some driver updates do not require EULA */ }

                singleCollObj = Activator.CreateInstance(collType);
                dynamic singleColl = singleCollObj!;
                singleColl.Add(matchedUpdate);

                // Step 1: Download single offer
                downloaderObj = session.CreateUpdateDownloader();
                dynamic downloader = downloaderObj!;
                downloader.Updates = singleColl;
                dlResultObj = downloader.Download();
                dynamic dlResult = dlResultObj!;
                int dlCode = (int)dlResult.ResultCode;
                if (dlCode != 2 && dlCode != 3)
                {
                    string dlMsg = $"Download WUA falhou (ResultCode={dlCode}).";
                    RecordHistory("Download de driver falhou", offer.Title, dlMsg);
                    return new DriverInstallOutcome(false, false, false, ActionLifecycleState.Failed,
                        offer.Title, offer.HardwareId, dlMsg);
                }

                // Step 2: Install single offer
                installerObj = session.CreateUpdateInstaller();
                dynamic installer = installerObj!;
                installer.Updates = singleColl;
                instResultObj = installer.Install();
                dynamic instResult = instResultObj!;
                int instCode = (int)instResult.ResultCode;
                bool rebootReq = false;
                try { rebootReq = (bool)instResult.RebootRequired; } catch { /* ignore */ }

                bool ok = instCode == 2;
                // Step 3: Post-install independent PnP readback (M-09 fix: fail if device not healthy and no reboot pending)
                var postSnap = InspectOffline();
                bool deviceHealthy = postSnap.AllPresentDevices.Any(d =>
                    d.HardwareId.Contains(offer.HardwareId, StringComparison.OrdinalIgnoreCase) &&
                    d.Classification == DriverClassification.NoProblemReported);

                bool verified = ok && (rebootReq || deviceHealthy);
                var finalState = !verified ? ActionLifecycleState.Failed
                    : rebootReq ? ActionLifecycleState.PendingRestart
                    : ActionLifecycleState.Persisted;

                string summary = verified
                    ? rebootReq
                        ? $"Driver '{offer.Title}' instalado via WUA; reinicialização do Windows pendente."
                        : $"Driver '{offer.Title}' instalado via WUA e dispositivo confirmado saudável via PnP."
                    : $"Instalação WUA falhou ou dispositivo permanece com erro após readback PnP (ResultCode={instCode}, healthy={deviceHealthy}).";

                RecordHistory(verified ? "Instalação WUA concluída" : "Instalação WUA falhou", offer.Title, summary);
                return new DriverInstallOutcome(verified, verified, rebootReq, finalState,
                    offer.Title, offer.HardwareId, summary);
            }
            catch (OperationCanceledException)
            {
                throw; // H-16 fix: never swallow user cancellation
            }
            catch (Exception ex)
            {
                string err = $"Falha controlada no WUA Downloader/Installer: {ex.Message}";
                RecordHistory("Erro na instalação WUA", offer.Title, err);
                return new DriverInstallOutcome(false, false, false, ActionLifecycleState.Failed,
                    offer.Title, offer.HardwareId, err);
            }
            finally
            {
                ReleaseComSafe(instResultObj);
                ReleaseComSafe(dlResultObj);
                ReleaseComSafe(matchedObj);
                ReleaseComSafe(installerObj);
                ReleaseComSafe(downloaderObj);
                ReleaseComSafe(singleCollObj);
                ReleaseComSafe(updatesObj);
                ReleaseComSafe(resultObj);
                ReleaseComSafe(searcherObj);
                ReleaseComSafe(sessionObj);
            }
        }, cancellationToken);
    }

    public static bool TryOpenWindowsUpdateSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public static bool TryOpenDeviceManager()
    {
        try
        {
            Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    private List<DriverDeviceInfo> EnumeratePresentDevices()
    {
        var list = new List<DriverDeviceInfo>();
        nint devInfoSet = SetupDiGetClassDevsW(nint.Zero, null, nint.Zero, DigcfPresent | DigcfAllClasses);
        if (devInfoSet == nint.Zero || devInfoSet == new nint(-1))
        {
            return list;
        }

        try
        {
            uint index = 0;
            while (index < 4096)
            {
                var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                if (!SetupDiEnumDeviceInfo(devInfoSet, index, ref devData))
                {
                    break;
                }

                index++;

                string instanceId = ReadInstanceId(devInfoSet, ref devData);
                string friendly = ReadStringProperty(devInfoSet, ref devData, SpdrpFriendlyName);
                string desc = ReadStringProperty(devInfoSet, ref devData, SpdrpDeviceDesc);
                string displayName = !string.IsNullOrWhiteSpace(friendly) ? friendly : (!string.IsNullOrWhiteSpace(desc) ? desc : instanceId);
                string devClass = ReadStringProperty(devInfoSet, ref devData, SpdrpClass);
                string mfg = ReadStringProperty(devInfoSet, ref devData, SpdrpMfg);
                string hwId = ReadMultiStringJoined(devInfoSet, ref devData, SpdrpHardwareId, SpdrpCompatibleIds);
                string driverKey = ReadStringProperty(devInfoSet, ref devData, SpdrpDriver);

                var (drvVersion, drvDate, drvProvider) = ReadDriverMetadataFromRegistry(driverKey);

                uint cmResult = CM_Get_DevNode_Status(out uint statusFlags, out uint problemCode, devData.DevInst, 0);
                bool statusValid = cmResult == 0;
                bool hasProblem = statusValid && (statusFlags & DnHasProblem) != 0;

                var obs = new PnpDeviceObservation(
                    Present: true,
                    StatusValid: statusValid,
                    HasProblem: statusValid ? hasProblem : null,
                    ProblemCode: hasProblem ? problemCode : null);

                var classification = IgnitePolicyContracts.ClassifyDriver(obs);
                string classLabel = classification switch
                {
                    DriverClassification.MissingDriver => "Driver ausente (Código 28)",
                    DriverClassification.NotConfigured => "Não configurado (Código 1)",
                    DriverClassification.DeviceProblem => $"Problema PnP (Código {problemCode})",
                    DriverClassification.NoProblemReported => "Sem problema reportado",
                    _ => "Estado desconhecido"
                };

                list.Add(new DriverDeviceInfo(
                    instanceId,
                    displayName,
                    string.IsNullOrWhiteSpace(devClass) ? "Outros dispositivos" : devClass,
                    string.IsNullOrWhiteSpace(mfg) ? "Desconhecido" : mfg,
                    string.IsNullOrWhiteSpace(hwId) ? "N/D" : hwId,
                    drvVersion,
                    drvDate,
                    drvProvider,
                    true,
                    statusValid,
                    hasProblem,
                    hasProblem ? problemCode : null,
                    classification,
                    DriverOfferState.NotScanned,
                    "A consultar no Windows Update",
                    classLabel));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return list
            .OrderBy(d => d.Classification switch
            {
                DriverClassification.MissingDriver => 0,
                DriverClassification.NotConfigured => 1,
                DriverClassification.DeviceProblem => 2,
                _ => 3
            })
            .ThenBy(d => d.DeviceClass, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ReadInstanceId(nint devInfoSet, ref SP_DEVINFO_DATA devData)
    {
        SetupDiGetDeviceInstanceIdW(devInfoSet, ref devData, null, 0, out uint req);
        if (req == 0 || req > 1024) return string.Empty;
        char[] buf = new char[req];
        return SetupDiGetDeviceInstanceIdW(devInfoSet, ref devData, buf, req, out _)
            ? new string(buf).TrimEnd('\0')
            : string.Empty;
    }

    private static string ReadStringProperty(nint devInfoSet, ref SP_DEVINFO_DATA devData, uint prop)
    {
        SetupDiGetDeviceRegistryPropertyW(devInfoSet, ref devData, prop, out _, null, 0, out uint req);
        if (req == 0 || req > 4096) return string.Empty;
        byte[] buf = new byte[req];
        if (!SetupDiGetDeviceRegistryPropertyW(devInfoSet, ref devData, prop, out _, buf, req, out _)) return string.Empty;
        return Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
    }

    private static string ReadMultiStringJoined(nint devInfoSet, ref SP_DEVINFO_DATA devData, uint primaryProp, uint secondaryProp)
    {
        var ids = new List<string>();
        foreach (uint prop in new[] { primaryProp, secondaryProp })
        {
            string raw = ReadStringProperty(devInfoSet, ref devData, prop);
            if (string.IsNullOrEmpty(raw)) continue;
            foreach (string part in raw.Split('\0', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!ids.Contains(part, StringComparer.OrdinalIgnoreCase)) ids.Add(part);
                if (ids.Count >= 6) break;
            }
        }
        return ids.Count > 0 ? string.Join("; ", ids) : string.Empty;
    }

    private static void ReleaseComSafe(object? comObj)
    {
        if (comObj is not null && Marshal.IsComObject(comObj))
        {
            try { Marshal.ReleaseComObject(comObj); } catch { /* ignore */ }
        }
    }

    private static (string Version, string Date, string Provider) ReadDriverMetadataFromRegistry(string driverKey)
    {
        if (string.IsNullOrWhiteSpace(driverKey)) return ("N/D", "N/D", "N/D");
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{driverKey}", writable: false);
            if (key is null) return ("N/D", "N/D", "N/D");
            string ver = key.GetValue("DriverVersion")?.ToString()?.Trim() ?? "N/D";
            string dt = key.GetValue("DriverDate")?.ToString()?.Trim() ?? "N/D";
            string prov = key.GetValue("ProviderName")?.ToString()?.Trim() ?? "N/D";
            return (ver, dt, prov);
        }
        catch
        {
            return ("N/D", "N/D", "N/D");
        }
    }

    private static bool IsWuaDriverSearchDisabledByPolicy()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", writable: false);
            if (key is null) return false;
            object? excludeDrivers = key.GetValue("ExcludeWUDriversInQualityUpdate");
            object? disableAccess = key.GetValue("DisableWindowsUpdateAccess");
            return (excludeDrivers is int ex && ex == 1) || (disableAccess is int da && da == 1);
        }
        catch { return false; }
    }

    private static string TryDynamicString(Func<string> getter, string fallback)
    {
        try
        {
            string? val = getter();
            return string.IsNullOrWhiteSpace(val) ? fallback : val.Trim();
        }
        catch { return fallback; }
    }

    private void RecordHistory(string eventType, string target, string summary)
    {
        lock (_historyLock)
        {
            _history.Add(new DriverHistoryEntry(DateTimeOffset.UtcNow, eventType, target, summary));
            if (_history.Count > 100) _history.RemoveAt(0);
        }
    }

    private List<DriverHistoryEntry> GetHistorySnapshot()
    {
        lock (_historyLock)
        {
            return _history.AsEnumerable().Reverse().Take(50).ToList();
        }
    }
}
