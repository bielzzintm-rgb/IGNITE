using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;
using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public enum ServiceInventoryBucket
{
    Selectable,
    AlreadyAdjusted,
    Protected,
    InUse,
    ContextOnly
}

public sealed record FullWindowsServiceRow(
    string ServiceName,
    string SimpleLabel,
    string DisplayName,
    string CurrentStartLabel,
    int CurrentStartType,
    bool CurrentDelayedAutoStart,
    string RuntimeStatusLabel,
    bool IsRunning,
    string ProposedActionLabel, // "Manter" | "Manual" | "Desativar"
    int ProposedStartType,      // -1 = keep, 3 = Manual, 4 = Disabled
    ServiceInventoryBucket Bucket,
    string BucketLabel,
    bool IsSelectable,
    string SimplePurpose,
    string EligibilityReason,
    string RiskLabel,
    string TechnicalDetails,
    int ActiveDependentCount,
    bool IsNativeSystem32);

public sealed record FullServicesInventorySnapshot(
    long InventoryGeneration,
    IReadOnlyList<FullWindowsServiceRow> Services,
    int TotalCount,
    int SelectableCount,
    int AlreadyAdjustedCount,
    int ProtectedCount,
    int InUseCount,
    int ContextOnlyCount,
    bool PolicyLocked,
    DateTimeOffset CapturedUtc);

public sealed record OptionalServiceCuratedEntry(
    string ServiceName,
    string DisplayName,
    int ProposedStartType, // 3 = Manual, 4 = Disabled
    string RiskLevel,
    string Rationale,
    string LostFunctionality,
    string AffectedFeature,
    string EvidenceSource,
    string ExpectedBenefitNote);

public sealed record OptionalServiceCandidateView(
    string ServiceName,
    string DisplayName,
    string CurrentStartLabel,
    int CurrentStartType,
    bool CurrentDelayedAutoStart,
    string CurrentStatus,
    string ProposedStartLabel,
    int ProposedStartType,
    bool IsEligible,
    bool IsSelectedByDefault,
    string EligibilityReason,
    string RiskLevel,
    string Rationale,
    string LostFunctionality,
    string AffectedFeature,
    string EvidenceSource,
    string ExpectedBenefitNote,
    int ActiveDependentCount);

public sealed record ServiceMutationOutcome(
    bool Succeeded,
    string ServiceName,
    ActionLifecycleState LifecycleState,
    string Summary);

/// <summary>
/// IGNITE 5.5 Conservative "Recomendado — serviços opcionais do Windows" Service Curator (DEB-SAFE-01..06, hardened P0-3 &amp; P2-1).
/// - Uses native Win32 Service Control Manager (QueryServiceConfigW/2W + ChangeServiceConfigW/2W including SERVICE_CONFIG_DELAYED_AUTO_START_INFO).
/// - Strictly verifies canonical System32 binary path prefix, zero active dependents (disposing handles cleanly), policy lock, and !alreadyOptimal.
/// - Protects Windows Update, Defender, Firewall, UAC, RPC, DCOM, PnP, Network/DNS/DHCP, Audio, Input, Storage, BitLocker, Auth, Anti-cheat, Streaming, Telemetry.
/// </summary>
public sealed class OptionalServicesDebloatService
{
    public const int ServiceAutoStart = 2;
    public const int ServiceDemandStart = 3; // Manual
    public const int ServiceDisabled = 4;

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceConfigDelayedAutoStartInfo = 3;
    private const uint ServiceNoChange = 0xFFFFFFFF;

    private static readonly HashSet<string> ProtectedCriticalServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "wuauserv", "UsoSvc", "WaaSMedicSvc", "TrustedInstaller", "BITS", "CryptSvc", "DoSvc",
        "WinDefend", "WdNisSvc", "Sense", "SecurityHealthService", "wscsvc", "mpssvc", "BFE",
        "EventLog", "RpcSs", "RpcEptMapper", "DcomLaunch", "PlugPlay", "Power", "LSM", "SamSs",
        "Dhcp", "Dnscache", "NlaSvc", "nsi", "LanmanWorkstation", "WlanSvc", "Audiosrv", "AudioEndpointBuilder",
        "BDESVC", "VaultSvc", "Winmgmt", "Schedule", "DiagTrack", "dmwappushservice",
        "vgc", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "Steam Client Service",
        "bthserv", "Spooler", "InstallService", "ClipSVC", "AppXSvc", "XboxGipSvc", "XblAuthManager", "XblGameSave", "XboxNetApiSvc",
        "SharedAccess", "WbioSrvc", "wisvc"
    };

    public static readonly IReadOnlyList<OptionalServiceCuratedEntry> ConservativeAllowlist =
    [
        new("RetailDemo", "Modo de demonstração de loja", ServiceDisabled, "R2",
            "Usado apenas em computadores expostos em vitrines de lojas; não tem função em PCs domésticos.",
            "Desativa o modo de mostruário de loja do Windows.",
            "Demonstração de loja",
            "Auditoria segura de serviços opcionais do Windows",
            "Evita inicialização de recurso de vitrine; totalmente reversível."),
        new("RemoteRegistry", "Acesso remoto ao Registro pela rede", ServiceDisabled, "R2",
            "Permite que outros computadores alterem configurações internas pela rede; desnecessário em casa e mais seguro desativado.",
            "Bloqueia edição remota de configurações pela rede local.",
            "Administração remota do Registro",
            "Boas práticas de segurança Microsoft",
            "Aumenta a segurança do computador sem impactar jogos ou programas."),
        new("WalletService", "Carteira legada da Microsoft", ServiceDisabled, "R2",
            "Serviço antigo de carteira digital que não é mais utilizado na maioria dos computadores.",
            "Desativa o serviço legado da Carteira Microsoft (pode ser restaurado em 1 clique).",
            "Carteira Microsoft antiga",
            "Auditoria segura de serviços opcionais do Windows",
            "Remove serviço opcional sem uso; totalmente reversível."),
        new("SCardSvr", "Leitor de cartão inteligente (Smart Card)", ServiceDisabled, "R2",
            "Usado apenas para leitores corporativos de crachá/cartão inteligente; desnecessário em PCs comuns e gamers.",
            "Desativa o suporte a leitores físicos de cartão inteligente corporativo.",
            "Cartões inteligentes corporativos",
            "Auditoria segura de serviços opcionais do Windows",
            "Mantém o sistema mais enxuto quando não há leitor de cartão inteligente."),
        new("ScDeviceEnum", "Detecção de leitor de cartão inteligente", ServiceDisabled, "R2",
            "Detecta leitores de cartão inteligente corporativos conectados ao computador.",
            "Desativa a detecção automática de leitores de cartão inteligente.",
            "Leitores de cartão inteligente",
            "Auditoria segura de serviços opcionais do Windows",
            "Complementa a limpeza de recursos corporativos não utilizados."),
        new("WpcMonSvc", "Controles dos Pais (Microsoft Family)", ServiceDisabled, "R2",
            "Monitoramento de controle parental do Windows; pode ser desativado com segurança em PCs sem restrição infantil.",
            "Desativa o monitoramento local de Controle dos Pais.",
            "Controles dos Pais do Windows",
            "Auditoria segura de serviços opcionais do Windows",
            "Reduz serviços opcionais sem uso em PCs de uso individual."),
        new("workfolderssvc", "Pastas de Trabalho corporativas", ServiceDisabled, "R2",
            "Sincroniza pastas de servidores de empresas; não é usado em computadores domésticos.",
            "Desativa a sincronização de Pastas de Trabalho corporativas.",
            "Pastas de Trabalho (empresas)",
            "Auditoria segura de serviços opcionais do Windows",
            "Remove recurso corporativo sem uso; totalmente reversível."),
        new("MapsBroker", "Atualização de Mapas Offline", ServiceDemandStart, "R1",
            "Baixa atualizações de mapas offline em segundo plano; seguro deixar em Manual quando você não usa o app Mapas offline.",
            "Mapas offline passam a atualizar apenas quando você abrir o aplicativo Mapas.",
            "Mapas Offline do Windows",
            "Auditoria segura de serviços opcionais do Windows",
            "Evita atividade em segundo plano ao ligar o computador."),
        new("Fax", "Serviço de Fax do Windows", ServiceDemandStart, "R1",
            "Serve apenas para enviar ou receber fax por modem telefônico; seguro deixar em Manual.",
            "Inicia somente se você abrir o recurso de Fax.",
            "Fax do Windows",
            "Auditoria segura de serviços opcionais do Windows",
            "Evita carregar serviço antigo de fax ao iniciar."),
        new("PhoneSvc", "Integração de telefonia / celular", ServiceDemandStart, "R1",
            "Gerencia chamadas e vínculo telefônico no Windows; seguro deixar em Manual quando não usa celular vinculado.",
            "Inicia automaticamente sob demanda se você abrir o app Vincular ao Celular.",
            "Vincular ao Celular / Telefonia",
            "Auditoria segura de serviços opcionais do Windows",
            "Evita inicialização automática ociosa."),
        new("WMPNetworkSvc", "Compartilhamento do Windows Media Player", ServiceDemandStart, "R1",
            "Compartilha músicas e vídeos do antigo Windows Media Player pela rede local.",
            "Compartilhamento de mídia do Media Player passa a iniciar apenas sob demanda.",
            "Windows Media Player em rede",
            "Auditoria segura de serviços opcionais do Windows",
            "Evita atividade de rede desnecessária em segundo plano."),
        new("icssvc", "Hotspot móvel (rotear internet do PC)", ServiceDemandStart, "R1",
            "Permite compartilhar a internet do computador com outros aparelhos; seguro manter em Manual.",
            "O Hotspot móvel continua funcionando normalmente quando você ativá-lo manualmente.",
            "Hotspot móvel do Windows",
            "Auditoria segura de serviços opcionais do Windows",
            "Inicia apenas quando você realmente ativar o Hotspot."),
        new("WiaRpc", "Eventos de scanner antigo", ServiceDemandStart, "R1",
            "Escuta botões físicos de scanners conectados; seguro manter em Manual quando não há scanner conectado.",
            "Scanners continuam funcionando sob demanda ao abrir o aplicativo de digitalização.",
            "Botões físicos de scanner",
            "Auditoria segura de serviços opcionais do Windows",
            "Evita serviço aguardando scanner sem necessidade."),
        new("SEMgrSvc", "Pagamentos e NFC do Windows", ServiceDemandStart, "R1",
            "Gerencia leitores de aproximação NFC e pagamentos integrados; raro em PCs desktop.",
            "Pagamentos por aproximação NFC passam a iniciar apenas sob demanda.",
            "NFC e Pagamentos",
            "Auditoria segura de serviços opcionais do Windows",
            "Evita inicialização automática em PCs sem leitor NFC."),
        new("TrkWks", "Rastreamento de links distribuídos em rede corporativa", ServiceDemandStart, "R1",
            "Mantém atalhos de arquivos sincronizados entre servidores de empresas; em PCs domésticos pode ficar em Manual.",
            "Atalhos locais continuam funcionando normalmente; inicia sob demanda se necessário.",
            "Links distribuídos em rede corporativa",
            "Referência WinUtil (serviços opcionais em Manual)",
            "Reduz atividade em segundo plano no boot sem afetar arquivos ou jogos."),
        new("lfsvc", "Serviço de geolocalização", ServiceDemandStart, "R1",
            "Fornece localização aproximada para apps do Windows; seguro manter em Manual para iniciar só quando solicitado.",
            "Inicia automaticamente sob demanda se você abrir um app que peça localização.",
            "Geolocalização do Windows",
            "Referência WinUtil (serviços opcionais em Manual)",
            "Evita inicialização automática sem uso; totalmente reversível."),
        new("WerSvc", "Relatórios de erro do Windows", ServiceDemandStart, "R1",
            "Envia relatórios automáticos de falhas de programas para a Microsoft; seguro manter em Manual.",
            "Relatórios de erro só iniciam quando acionados manualmente ou sob demanda.",
            "Relatório de erros Microsoft",
            "Referência WinUtil (serviços opcionais em Manual)",
            "Reduz coleta automática de relatórios de erro em segundo plano."),
        new("stisvc", "Aquisição de imagens (scanners)", ServiceDemandStart, "R1",
            "Usado por scanners físicos antigos; seguro manter em Manual quando não há scanner ligado direto.",
            "Scanners continuam funcionando sob demanda ao abrir o software de digitalização.",
            "Scanners físicos",
            "Referência WinUtil (serviços opcionais em Manual)",
            "Evita manter serviço de scanner carregado sem equipamento conectado.")
    ];

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct QUERY_SERVICE_CONFIG
    {
        public uint dwServiceType;
        public uint dwStartType;
        public uint dwErrorControl;
        public nint lpBinaryPathName;
        public nint lpLoadOrderGroup;
        public uint dwTagId;
        public nint lpDependencies;
        public nint lpServiceStartName;
        public nint lpDisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_DELAYED_AUTO_START_INFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fDelayedAutostart;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenServiceW(nint scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(nint handle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfigW(nint service, nint buffer, uint bufferSize, out uint bytesNeeded);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfig2W(nint service, uint infoLevel, nint buffer, uint bufferSize, out uint bytesNeeded);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(
        nint service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        nint tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2W(nint service, uint infoLevel, ref SERVICE_DELAYED_AUTO_START_INFO info);

    private readonly RecoveryJournalStore _journal;
    private readonly ServiceSelectionPolicyCatalog _policyCatalog;
    private static long _inventoryGenerationCounter;

    public ServiceSelectionPolicyCatalog PolicyCatalog => _policyCatalog;

    public OptionalServicesDebloatService(
        RecoveryJournalStore journal,
        ServiceSelectionPolicyCatalog? policyCatalog = null)
    {
        _journal = journal;
        _policyCatalog = policyCatalog ?? ServiceSelectionPolicyCatalog.LoadFromCatalogOrFailClosed();
    }

    public static bool IsProtectedService(string? serviceName) =>
        string.IsNullOrWhiteSpace(serviceName)
        || ProtectedCriticalServices.Contains(serviceName.Trim())
        || !Ignite55Contracts.IsSafeServiceName(serviceName);

    /// <summary>
    /// IGNITE 6.0 Full Windows SCM Inventory (AC213–AC221, docs/19_DEBLOAT_SELECTIVO_6.0.md):
    /// Enumerates ALL accessible services via native SCM, enriches with the 30 discovery hints (when present),
    /// NEVER proposes Disabled -> Manual, and strictly separates Selectable / AlreadyAdjusted / Protected / InUse / ContextOnly.
    /// </summary>
    public FullServicesInventorySnapshot InspectFullServicesInventory(PlainLanguageAndHintsCatalog? hintsCatalog = null)
    {
        long gen = Interlocked.Increment(ref _inventoryGenerationCounter);
        bool policyLocked = IsServicesPolicyLocked();
        var hints = hintsCatalog ?? PlainLanguageAndHintsCatalog.LoadFromCatalogOrFallback();
        var curatedMap = ConservativeAllowlist.ToDictionary(c => c.ServiceName, StringComparer.OrdinalIgnoreCase);

        var rows = new List<FullWindowsServiceRow>();
        nint scm = OpenSCManagerW(null, null, ScManagerConnect);
        try
        {
            ServiceController[] all = [];
            try { all = ServiceController.GetServices(); } catch { all = []; }

            try
            {
                foreach (var sc in all)
                {
                    try
                    {
                        string svcName = sc.ServiceName ?? "";
                        if (string.IsNullOrWhiteSpace(svcName)) continue;
                        string dispName = string.IsNullOrWhiteSpace(sc.DisplayName) ? svcName : sc.DisplayName;
                        bool isRunning = true; // P1-4 fix: fail-closed until verified Stopped
                        string runtimePt = "Desconhecido";
                        int activeDeps = 1; // P1-4 fix: fail-closed until verified 0

                        try
                        {
                            var st = sc.Status;
                            isRunning = st is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
                            runtimePt = st switch
                            {
                                ServiceControllerStatus.Running => "Em execução",
                                ServiceControllerStatus.Stopped => "Parado",
                                ServiceControllerStatus.Paused => "Pausado",
                                ServiceControllerStatus.StartPending => "Iniciando",
                                ServiceControllerStatus.StopPending => "Parando",
                                _ => st.ToString()
                            };
                        }
                        catch { isRunning = true; }

                        ServiceController[]? deps = null;
                        try
                        {
                            deps = sc.DependentServices;
                            activeDeps = deps.Count(d => d.Status != ServiceControllerStatus.Stopped);
                        }
                        catch { activeDeps = 1; }
                        finally
                        {
                            if (deps is not null)
                            {
                                foreach (var d in deps) { try { d.Dispose(); } catch { } }
                            }
                        }

                    int startType = -1;
                    bool delayedAuto = false;
                    string binPath = "";
                    bool cfgOk = scm != nint.Zero && TryReadServiceConfigWithHandle(scm, svcName, out startType, out delayedAuto, out binPath);
                    if (!cfgOk) { startType = -1; delayedAuto = false; binPath = ""; }

                    bool isNative = cfgOk && IsCanonicalSystem32Binary(binPath);
                    string startLabel = startType >= 0 ? FormatStartType(startType, delayedAuto) : "Não verificado";

                    var hint = hints.GetServiceHint(svcName);
                    curatedMap.TryGetValue(svcName, out var curated);

                    string simpleLabel = hint?.SimpleLabel ?? curated?.DisplayName ?? dispName;
                    string simplePurpose = hint?.Purpose ?? curated?.Rationale ?? (isNative ? "Serviço nativo do Windows." : "Serviço instalado por aplicativo ou driver.");

                    bool isProtected = IsProtectedService(svcName)
                        || string.Equals(hint?.Classification, "protected", StringComparison.OrdinalIgnoreCase);

                    ServiceInventoryBucket bucket;
                    string bucketLabel;
                    bool selectable = false;
                    string proposedLabel = "Manter";
                    int proposedStart = -1;
                    string reason;
                    string riskLabel = "Só consulta";

                    if (isProtected)
                    {
                        bucket = ServiceInventoryBucket.Protected;
                        bucketLabel = "Protegido";
                        reason = "Essencial para segurança, atualizações, rede, áudio, periféricos ou jogos; nunca pode ser alterado.";
                    }
                    else if (policyLocked)
                    {
                        bucket = ServiceInventoryBucket.Protected;
                        bucketLabel = "Gerenciado";
                        reason = "Bloqueado por política corporativa ou MDM deste Windows.";
                    }
                    else if (curated is not null && cfgOk)
                    {
                        // B08 fix: single central versioned write-allowlist authority (catalog/service_selection_policy.json, deny-by-default)!
                        bool policyAuthorized = _policyCatalog.IsAuthorizedForWrite(svcName);

                        // Strictly enforce AC218: NEVER propose Disabled -> Manual!
                        string startToken = startType switch
                        {
                            ServiceAutoStart => "Automatic",
                            ServiceDemandStart => "Manual",
                            ServiceDisabled => "Disabled",
                            _ => "Unknown"
                        };
                        string desiredToken = curated.ProposedStartType == ServiceDisabled ? "Disabled" : "Manual";

                        var model = new ServiceContractModel(
                            Id: svcName,
                            Start: startToken,
                            Desired: desiredToken,
                            Native: isNative,
                            Known: cfgOk,
                            Allowed: !isProtected && policyAuthorized,
                            Homologated: policyAuthorized,
                            DependencySafe: activeDeps == 0,
                            FeatureUnused: true,
                            PolicyOk: !policyLocked,
                            Active: isRunning);

                        bool alreadyOptimal = startType == curated.ProposedStartType
                            || startType == ServiceDisabled;

                        // P2-6 fix: report AlreadyAdjusted / InUse accurately BEFORE reporting Não homologado!
                        if (alreadyOptimal)
                        {
                            bucket = ServiceInventoryBucket.AlreadyAdjusted;
                            bucketLabel = "Já ajustado";
                            proposedLabel = "Manter";
                            proposedStart = -1;
                            reason = $"Já está em {startLabel} — nenhuma mudança necessária.";
                        }
                        else if (isRunning || activeDeps > 0)
                        {
                            bucket = ServiceInventoryBucket.InUse;
                            bucketLabel = "Em uso";
                            proposedLabel = "Manter";
                            proposedStart = -1;
                            reason = isRunning
                                ? "Serviço atualmente em execução; o IGNITE não encerra serviços ativos automaticamente."
                                : $"Possui {activeDeps} serviço(s) dependente(s) ativo(s).";
                        }
                        else if (!policyAuthorized)
                        {
                            bucket = ServiceInventoryBucket.ContextOnly;
                            bucketLabel = "Somente consulta";
                            proposedLabel = "Manter";
                            proposedStart = -1;
                            reason = "Serviço mantido apenas para consulta pela política de segurança do IGNITE.";
                        }
                        else if (model.IsEligible)
                        {
                            bucket = ServiceInventoryBucket.Selectable;
                            bucketLabel = "Selecionável";
                            selectable = true;
                            proposedStart = curated.ProposedStartType;
                            proposedLabel = curated.ProposedStartType == ServiceDisabled ? "Desativar" : "Manual";
                            riskLabel = curated.ProposedStartType == ServiceDisabled ? "Mudança reversível" : "Ajuste leve";
                            reason = $"Pode ser alterado de {startLabel} para {proposedLabel} com cópia de segurança para restaurar quando quiser.";
                        }
                        else
                        {
                            bucket = ServiceInventoryBucket.ContextOnly;
                            bucketLabel = "Somente consulta";
                            reason = !isNative
                                ? "Binário fora de System32; mantido fora da alteração automática."
                                : $"Estado atual ({startLabel}) não elegível para alteração automática.";
                        }
                    }
                    else if (isRunning)
                    {
                        bucket = ServiceInventoryBucket.InUse;
                        bucketLabel = "Em uso";
                        reason = "Serviço ativo neste momento; exibido apenas para transparência.";
                    }
                    else if (startType == ServiceDisabled)
                    {
                        bucket = ServiceInventoryBucket.AlreadyAdjusted;
                        bucketLabel = "Desativado";
                        reason = "Serviço já desativado no Windows — nenhuma alteração sugerida.";
                    }
                    else
                    {
                        bucket = ServiceInventoryBucket.ContextOnly;
                        bucketLabel = hint is not null ? "Opcional (contexto)" : "Somente consulta";
                        reason = hint is not null
                            ? $"Avaliação contextual ({hint.Purpose}); mantido sem alteração automática."
                            : "Serviço inventariado do Windows sem homologação para desativação automática.";
                    }

                    string tech = $"ID SCM: {svcName} | Nome: {dispName} | Inicialização: {startLabel} | Runtime: {runtimePt} | Dependentes ativos: {activeDeps} | Binário System32: {(isNative ? "Sim" : "Não")} | Path: {(string.IsNullOrWhiteSpace(binPath) ? "N/D" : binPath)}";

                    rows.Add(new FullWindowsServiceRow(
                        svcName,
                        simpleLabel,
                        dispName,
                        startLabel,
                        startType,
                        delayedAuto,
                        runtimePt,
                        isRunning,
                        proposedLabel,
                        proposedStart,
                        bucket,
                        bucketLabel,
                        selectable,
                        simplePurpose,
                        reason,
                        riskLabel,
                        tech,
                        activeDeps,
                        isNative));
                    }
                    catch
                    {
                        // Skip transient per-user/inaccessible service safely without aborting enumeration
                    }
                }
            }
            finally
            {
                // P2-1 fix: guarantee disposal of ALL ServiceController instances even if loop fails mid-way
                foreach (var sc in all)
                {
                    try { sc.Dispose(); } catch { }
                }
            }
        }
        finally
        {
            if (scm != nint.Zero) _ = CloseServiceHandle(scm);
        }

        var ordered = rows
            .OrderBy(r => r.Bucket switch
            {
                ServiceInventoryBucket.Selectable => 0,
                ServiceInventoryBucket.AlreadyAdjusted => 1,
                ServiceInventoryBucket.InUse => 2,
                ServiceInventoryBucket.ContextOnly => 3,
                _ => 4
            })
            .ThenBy(r => r.SimpleLabel, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new FullServicesInventorySnapshot(
            gen,
            ordered,
            ordered.Count,
            ordered.Count(r => r.Bucket == ServiceInventoryBucket.Selectable),
            ordered.Count(r => r.Bucket == ServiceInventoryBucket.AlreadyAdjusted),
            ordered.Count(r => r.Bucket == ServiceInventoryBucket.Protected),
            ordered.Count(r => r.Bucket == ServiceInventoryBucket.InUse),
            ordered.Count(r => r.Bucket == ServiceInventoryBucket.ContextOnly),
            policyLocked,
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Shared single-source-of-truth eligibility check used by BOTH UI inspection and AdminBroker enforcement (P0-3, P2-1, B08).
    /// Enforces central versioned policy authority (catalog/service_selection_policy.json, deny-by-default).
    /// </summary>
    public static (bool Eligible, int StartType, bool DelayedAutoStart, string Status, int ActiveDependents, string Reason) EvaluateSingleServiceEligibility(
        OptionalServiceCuratedEntry entry,
        ServiceSelectionPolicyCatalog? policyCatalog = null)
    {
        if (IsProtectedService(entry.ServiceName))
            return (false, -1, false, "Protegido", 0, "Serviço protegido pela política imutável.");

        var policy = policyCatalog ?? ServiceSelectionPolicyCatalog.LoadFromCatalogOrFailClosed();
        if (!policy.IsAuthorizedForWrite(entry.ServiceName))
            return (false, -1, false, "Não homologado", 0, "Bloqueado pela política central (catalog/service_selection_policy.json: default_services_write_allowlist não autoriza escrita).");

        if (IsServicesPolicyLocked())
            return (false, -1, false, "Gerenciado", 0, "Bloqueado: política corporativa/MDM ativa.");

        string statusStr;
        bool isRunning;
        int activeDependents;
        try
        {
            using var sc = new ServiceController(entry.ServiceName);
            var st = sc.Status;
            statusStr = st.ToString();
            isRunning = st is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
            ServiceController[]? deps = null;
            try
            {
                deps = sc.DependentServices;
                activeDependents = deps.Count(d => d.Status != ServiceControllerStatus.Stopped);
            }
            catch
            {
                activeDependents = 1; // Fail-closed on unknown dependents
            }
            finally
            {
                // P2-1 fix: dispose every ServiceController handle returned by DependentServices
                if (deps is not null)
                {
                    foreach (var d in deps) { try { d.Dispose(); } catch { } }
                }
            }
        }
        catch (InvalidOperationException)
        {
            return (false, -1, false, "Ausente", 0, "Serviço não instalado nesta edição/build.");
        }
        catch
        {
            return (false, -1, false, "Erro", 1, "Falha ao consultar estado/dependências do serviço.");
        }

        if (!TryReadServiceConfig(entry.ServiceName, out int startType, out bool delayedAuto, out string binaryPath))
            return (false, -1, false, statusStr, activeDependents, "Não foi possível ler a configuração SCM do serviço.");

        if (!IsCanonicalSystem32Binary(binaryPath))
            return (false, startType, delayedAuto, statusStr, activeDependents, "Bloqueado: binário fora de System32.");

        if (isRunning)
            return (false, startType, delayedAuto, statusStr, activeDependents, "Bloqueado: serviço está em execução no momento.");

        if (activeDependents > 0)
            return (false, startType, delayedAuto, statusStr, activeDependents, $"Bloqueado: possui {activeDependents} serviço(s) dependente(s) ativo(s).");

        // Never enable a Disabled service or touch one already at/safer than ProposedStartType (P0-3 & AC218 fix!)
        bool alreadyOptimal = startType == entry.ProposedStartType || startType == ServiceDisabled;
        if (alreadyOptimal)
            return (false, startType, delayedAuto, statusStr, activeDependents, $"Já ajustado ({FormatStartType(startType, delayedAuto)}) — nenhuma mudança necessária.");

        bool eligible = startType == ServiceAutoStart
            || (entry.ProposedStartType == ServiceDisabled && startType == ServiceDemandStart);
        string reason = eligible
            ? $"Elegível ({FormatStartType(startType, delayedAuto)} → {FormatStartType(entry.ProposedStartType, false)})."
            : $"Mantido fora do ajuste ({FormatStartType(startType, delayedAuto)}).";

        return (eligible, startType, delayedAuto, statusStr, activeDependents, reason);
    }

    public IReadOnlyList<OptionalServiceCandidateView> InspectRecommendedCandidates()
    {
        var results = new List<OptionalServiceCandidateView>();
        foreach (var entry in ConservativeAllowlist)
        {
            var eval = EvaluateSingleServiceEligibility(entry, _policyCatalog);
            if (eval.StartType < 0 && eval.Status == "Ausente")
                continue;

            string proposedLabel = eval.Eligible
                ? FormatStartType(entry.ProposedStartType, false)
                : "Manter";
            results.Add(new OptionalServiceCandidateView(
                entry.ServiceName,
                entry.DisplayName,
                eval.StartType >= 0 ? FormatStartType(eval.StartType, eval.DelayedAutoStart) : "N/D",
                eval.StartType,
                eval.DelayedAutoStart,
                eval.Status,
                proposedLabel,
                eval.Eligible ? entry.ProposedStartType : -1,
                eval.Eligible,
                IsSelectedByDefault: eval.Eligible,
                eval.Reason,
                entry.RiskLevel,
                entry.Rationale,
                entry.LostFunctionality,
                entry.AffectedFeature,
                entry.EvidenceSource,
                entry.ExpectedBenefitNote,
                eval.ActiveDependents));
        }
        return results;
    }

    /// <summary>
    /// P2-1 fix: parses executable path token, expands %SystemRoot%, canonicalizes, and requires strict System32 prefix.
    /// </summary>
    public static bool IsCanonicalSystem32Binary(string? rawCommandLine)
    {
        if (string.IsNullOrWhiteSpace(rawCommandLine)) return false;
        string trimmed = rawCommandLine.Trim();
        string exeToken;
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote <= 1) return false;
            exeToken = trimmed[1..endQuote];
        }
        else
        {
            int space = trimmed.IndexOf(' ');
            exeToken = space > 0 ? trimmed[..space] : trimmed;
        }

        string expanded = Environment.ExpandEnvironmentVariables(exeToken);
        if (!Ignite55Contracts.ValidateLocalScopePath(expanded, out _))
            return false;

        try
        {
            string fullExe = Path.GetFullPath(expanded);
            string sysDir = Path.GetFullPath(Environment.SystemDirectory).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return fullExe.StartsWith(sysDir, StringComparison.OrdinalIgnoreCase) && File.Exists(fullExe);
        }
        catch { return false; }
    }

    public static bool TryReadServiceConfig(string serviceName, out int startType, out bool delayedAutoStart, out string binaryPath)
    {
        startType = -1;
        delayedAutoStart = false;
        binaryPath = "";
        if (!Ignite55Contracts.IsSafeServiceName(serviceName))
            return false;

        nint scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == nint.Zero) return false;
        try
        {
            return TryReadServiceConfigWithHandle(scm, serviceName, out startType, out delayedAutoStart, out binaryPath);
        }
        finally
        {
            _ = CloseServiceHandle(scm);
        }
    }

    private static bool TryReadServiceConfigWithHandle(nint scm, string serviceName, out int startType, out bool delayedAutoStart, out string binaryPath)
    {
        startType = -1;
        delayedAutoStart = false;
        binaryPath = "";
        if (!Ignite55Contracts.IsSafeServiceName(serviceName))
            return false;

        nint svc = OpenServiceW(scm, serviceName, ServiceQueryConfig);
        if (svc == nint.Zero) return false;
        try
        {
            _ = QueryServiceConfigW(svc, nint.Zero, 0, out uint needed);
            if (needed == 0 || needed > 65536) return false;
            nint buf = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!QueryServiceConfigW(svc, buf, needed, out _))
                    return false;
                var cfg = Marshal.PtrToStructure<QUERY_SERVICE_CONFIG>(buf);
                startType = (int)cfg.dwStartType;
                binaryPath = cfg.lpBinaryPathName != nint.Zero ? Marshal.PtrToStringUni(cfg.lpBinaryPathName) ?? "" : "";
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }

            if (startType == ServiceAutoStart)
            {
                nint delayedBuf = Marshal.AllocHGlobal(Marshal.SizeOf<SERVICE_DELAYED_AUTO_START_INFO>());
                try
                {
                    if (QueryServiceConfig2W(svc, ServiceConfigDelayedAutoStartInfo, delayedBuf, (uint)Marshal.SizeOf<SERVICE_DELAYED_AUTO_START_INFO>(), out _))
                    {
                        var info = Marshal.PtrToStructure<SERVICE_DELAYED_AUTO_START_INFO>(delayedBuf);
                        delayedAutoStart = info.fDelayedAutostart;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(delayedBuf);
                }
            }
            return true;
        }
        finally
        {
            _ = CloseServiceHandle(svc);
        }
    }

    /// <summary>
    /// P0-3 fix: changes StartType AND explicitly writes SERVICE_CONFIG_DELAYED_AUTO_START_INFO via ChangeServiceConfig2W!
    /// </summary>
    public static bool ChangeServiceStartTypeNative(string serviceName, int newStartType, bool? delayedAutoStart, out string error)
    {
        error = "";
        if (IsProtectedService(serviceName))
        {
            error = $"Serviço '{serviceName}' é protegido e não pode ser alterado.";
            return false;
        }
        if (newStartType is not (ServiceAutoStart or ServiceDemandStart or ServiceDisabled))
        {
            error = $"Tipo de inicialização {newStartType} fora da allowlist.";
            return false;
        }

        nint scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == nint.Zero)
        {
            error = $"OpenSCManagerW falhou (Win32 {Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            nint svc = OpenServiceW(scm, serviceName, ServiceChangeConfig | ServiceQueryConfig);
            if (svc == nint.Zero)
            {
                error = $"OpenServiceW('{serviceName}') falhou (Win32 {Marshal.GetLastWin32Error()} — requer privilégio administrativo via Broker).";
                return false;
            }

            try
            {
                if (!ChangeServiceConfigW(svc, ServiceNoChange, (uint)newStartType, ServiceNoChange, null, null, nint.Zero, null, null, null, null))
                {
                    error = $"ChangeServiceConfigW falhou (Win32 {Marshal.GetLastWin32Error()}).";
                    return false;
                }

                if (newStartType == ServiceAutoStart && delayedAutoStart.HasValue)
                {
                    var dInfo = new SERVICE_DELAYED_AUTO_START_INFO { fDelayedAutostart = delayedAutoStart.Value };
                    if (!ChangeServiceConfig2W(svc, ServiceConfigDelayedAutoStartInfo, ref dInfo))
                    {
                        error = $"ChangeServiceConfig2W(DelayedAutoStart) falhou (Win32 {Marshal.GetLastWin32Error()}).";
                        return false;
                    }
                }
                return true;
            }
            finally
            {
                _ = CloseServiceHandle(svc);
            }
        }
        finally
        {
            _ = CloseServiceHandle(scm);
        }
    }

    public static bool ChangeServiceStartTypeNative(string serviceName, int newStartType, out string error) =>
        ChangeServiceStartTypeNative(serviceName, newStartType, delayedAutoStart: null, out error);

    public IReadOnlyList<ServiceDebloatSnapshotRecord> GetSavedSnapshots() => _journal.GetServiceDebloatSnapshots();

    public static string FormatStartType(int startType, bool delayedAuto) => startType switch
    {
        ServiceAutoStart => delayedAuto ? "Automático (Atrasado)" : "Automático",
        ServiceDemandStart => "Manual",
        ServiceDisabled => "Desativado",
        _ => $"Outro ({startType})"
    };

    private static bool IsServicesPolicyLocked()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\PolicyManager\current\device\System");
            return k?.GetValue("AllowTelemetry") is int v && v == 0 && k.GetValue("ConfigureTelemetryOptInSettingsUx") is not null;
        }
        catch { return true; } // P2-1 fix: fail closed on policy read failure
    }
}
