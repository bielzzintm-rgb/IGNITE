using System.Text;
using System.Text.Json;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.AdminBroker;

/// <summary>
/// Strict fail-closed IPC request validator for Nexcore.AdminBroker (AC19).
/// Blocks: oversize payloads, invalid schema, unknown operations, shell payloads,
/// replayed nonces, expired timestamps, SID mismatch, and unsafe paths.
/// </summary>
public sealed class BrokerRequestValidator
{
    private readonly Dictionary<string, DateTimeOffset> _seenNonces = new(StringComparer.Ordinal);
    private readonly object _lock = new();
    private readonly string _expectedCallerSid;

    public BrokerRequestValidator(string expectedCallerSid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedCallerSid);
        _expectedCallerSid = expectedCallerSid;
    }

    public (bool Valid, BrokerRequest? Request, string ErrorCode, string ErrorMessage) ValidateRawPayload(
        ReadOnlySpan<byte> utf8Payload,
        DateTimeOffset? nowUtc = null)
    {
        if (utf8Payload.IsEmpty)
        {
            return (false, null, "ERR_EMPTY", "Payload IPC vazio rejeitado.");
        }

        if (utf8Payload.Length > BrokerConstants.MaxPayloadBytes)
        {
            return (false, null, "ERR_OVERSIZE", $"Payload excede limite de {BrokerConstants.MaxPayloadBytes} bytes.");
        }

        BrokerRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<BrokerRequest>(utf8Payload);
        }
        catch (JsonException)
        {
            return (false, null, "ERR_MALFORMED_JSON", "Schema JSON malformado rejeitado.");
        }

        if (req is null)
        {
            return (false, null, "ERR_NULL_REQUEST", "Requisição nula rejeitada.");
        }

        return ValidateRequest(req, nowUtc);
    }

    public (bool Valid, BrokerRequest? Request, string ErrorCode, string ErrorMessage) ValidateRequest(
        BrokerRequest req,
        DateTimeOffset? nowUtc = null)
    {
        if (req.ProtocolVersion != BrokerConstants.ProtocolVersion)
        {
            return (false, null, "ERR_VERSION", $"Versão de protocolo não suportada: {req.ProtocolVersion}.");
        }

        if (string.IsNullOrWhiteSpace(req.OperationId) || Ignite55Contracts.IsRetiredAction(req.OperationId) || !BrokerConstants.AllowlistedOperations.Contains(req.OperationId))
        {
            return (false, null, "ERR_NOT_ALLOWLISTED", $"Operação '{req.OperationId}' aposentada ou não presente na allowlist do broker.");
        }

        if (req.CorrelationId == Guid.Empty)
        {
            return (false, null, "ERR_CORRELATION", "CorrelationId obrigatório.");
        }

        if (string.IsNullOrWhiteSpace(req.Nonce) || req.Nonce.Length < 16 || req.Nonce.Length > 128)
        {
            return (false, null, "ERR_NONCE_FORMAT", "Nonce inválido (16–128 caracteres obrigatórios).");
        }

        if (!string.Equals(req.CallerSid, _expectedCallerSid, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, "ERR_SID_MISMATCH", "Identidade SID do chamador não corresponde ao usuário autorizado.");
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        double skew = Math.Abs((now - req.IssuedUtc).TotalSeconds);
        if (skew > BrokerConstants.MaxClockSkewSeconds)
        {
            return (false, null, "ERR_EXPIRED", $"Requisição fora da janela temporal permitida ({skew:F0}s).");
        }

        // H-02 fix: reject null Parameters fail-closed (never allow validation bypass or NRE)
        if (req.Parameters is null)
        {
            return (false, null, "ERR_MISSING_PARAMS", "Objeto Parameters obrigatório.");
        }

        foreach (var kv in req.Parameters)
            {
                if (SafetyPolicy.ForbiddenCatalogPayloadKeys.Contains(kv.Key))
                {
                    return (false, null, "ERR_FORBIDDEN_PARAM", $"Parâmetro proibido '{kv.Key}' rejeitado.");
                }

                // H-01 fix: reject null parameter values fail-closed (no NullReferenceException in downstream validators)
                if (kv.Value is null || kv.Value.Contains('\0') || kv.Value.Length > 1024)
                {
                    return (false, null, "ERR_PARAM_VALUE", $"Valor de parâmetro inválido ou nulo em '{kv.Key}'.");
                }
            }

            if (req.OperationId.Equals("power.plan.switch", StringComparison.OrdinalIgnoreCase))
            {
                if (!req.Parameters.TryGetValue("targetPlanGuid", out string? guidStr) || !Guid.TryParse(guidStr, out _))
                {
                    return (false, null, "ERR_INVALID_GUID", "targetPlanGuid deve ser um GUID válido.");
                }
            }

            if (req.OperationId.Equals("storage.temp.confirmed", StringComparison.OrdinalIgnoreCase))
            {
                if (!req.Parameters.TryGetValue("targetPath", out string? path) || string.IsNullOrWhiteSpace(path))
                {
                    return (false, null, "ERR_MISSING_PATH", "targetPath obrigatório.");
                }

                string[] allowedRoots =
                [
                    Path.GetTempPath(),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "temp"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXCORE", "temp")
                ];

                if (!SafetyPolicy.IsSafeContainedPath(path, allowedRoots))
                {
                    return (false, null, "ERR_UNSAFE_PATH", "Caminho fora das raízes temporárias permitidas ou contendo traversal.");
                }
            }

            // IGNITE 5.1 adversarial guards: reject /ResetBase, --remove/--move/--copy, shell chars, UNC/ADS/reparse
            if (Ignite51Contracts.ContainsForbiddenDismCleanupFlag(req.Parameters.Values) ||
                Ignite51Contracts.ContainsForbiddenClamAvFlag(req.Parameters.Values))
            {
                return (false, null, "ERR_FORBIDDEN_FLAG", "Flag proibida (/ResetBase, --remove, --move, --copy ou shell) rejeitada.");
            }

            if (req.OperationId.Equals("storage.disk.scan", StringComparison.OrdinalIgnoreCase))
            {
                if (!req.Parameters.TryGetValue("driveLetter", out string? dl) ||
                    string.IsNullOrWhiteSpace(dl) ||
                    dl.Trim().Length != 2 ||
                    !char.IsAsciiLetter(dl.Trim()[0]) ||
                    dl.Trim()[1] != ':')
                {
                    return (false, null, "ERR_INVALID_VOLUME", "driveLetter deve ser uma letra de volume local válida (ex.: C:).");
                }
            }

            if (req.OperationId.Equals("security.vault.isolate", StringComparison.OrdinalIgnoreCase))
            {
                if (!req.Parameters.TryGetValue("targetPath", out string? vp) ||
                    string.IsNullOrWhiteSpace(vp))
                {
                    return (false, null, "ERR_INVALID_VAULT_TARGET", "Caminho alvo de quarentena obrigatório.");
                }
                string vpt = vp.Trim();
                // H-01 fix: guard Length >= 3 before IndexOf(':', 2) and reject both \\ and // UNC prefixes
                if (vpt.Length < 3 ||
                    vpt.StartsWith(@"\\", StringComparison.Ordinal) ||
                    vpt.StartsWith("//", StringComparison.Ordinal) ||
                    vpt.IndexOf(':', 2) >= 0)
                {
                    return (false, null, "ERR_INVALID_VAULT_TARGET", "Caminho alvo de quarentena inválido (UNC/ADS/curto proibido).");
                }
            }

            // P0-1, P0-2, P0-3 fix: strict per-operation parameter validators BEFORE DryRun/Dispatch for all IGNITE 5.5 & 6.0 ops
            if (req.OperationId.Equals("debloat.services.apply", StringComparison.OrdinalIgnoreCase)
                || req.OperationId.Equals("debloat.services.restore", StringComparison.OrdinalIgnoreCase)
                || req.OperationId.Equals("service.optional.native.manual", StringComparison.OrdinalIgnoreCase)
                || req.OperationId.Equals("service.optional.native.disable", StringComparison.OrdinalIgnoreCase)
                || req.OperationId.Equals("service.restore.selected", StringComparison.OrdinalIgnoreCase))
            {
                if (!req.Parameters.TryGetValue("serviceName", out string? sn) || !Ignite55Contracts.IsSafeServiceName(sn))
                    return (false, null, "ERR_INVALID_SERVICE", "serviceName inválido ou ausente.");
                if (Nexcore.Windows.Services.OptionalServicesDebloatService.IsProtectedService(sn))
                    return (false, null, "BLOCKED_PROTECTED_SERVICE", $"Serviço '{sn}' é protegido pela política imutável.");
                if (!req.DryRun && req.OperationId.Equals("service.optional.native.disable", StringComparison.OrdinalIgnoreCase))
                {
                    if (!req.Parameters.TryGetValue("explicitR2Consent", out string? r2c) || !string.Equals(r2c, "true", StringComparison.OrdinalIgnoreCase))
                        return (false, null, "ERR_R2_CONSENT_REQUIRED", "service.optional.native.disable exige explicitR2Consent=true.");
                }
            }

            if (req.OperationId.Equals("power.profile.boost.factory", StringComparison.OrdinalIgnoreCase))
            {
                if (req.Parameters.ContainsKey("frequencyRequest")
                    || req.Parameters.ContainsKey("fixedFrequencyGhz")
                    || req.Parameters.ContainsKey("voltageOffset"))
                {
                    return (false, null, "BLOCKED_FIXED_FREQ_OVERRIDE", "Boost de fábrica nunca aceita frequência fixa ou ajuste de tensão (AC230/AC234).");
                }
            }

            if (!req.DryRun && (req.OperationId.Equals("system.hibernate.disable", StringComparison.OrdinalIgnoreCase)
                || req.OperationId.Equals("system.hibernate.restore", StringComparison.OrdinalIgnoreCase)))
            {
                if (!req.Parameters.TryGetValue("explicitR2Consent", out string? hr2) || !string.Equals(hr2, "true", StringComparison.OrdinalIgnoreCase))
                    return (false, null, "ERR_R2_CONSENT_REQUIRED", "Operação de hibernação exige explicitR2Consent=true.");
            }

            if (req.OperationId.Equals("network.dns.apply", StringComparison.OrdinalIgnoreCase)
                || req.OperationId.Equals("network.dns.automatic", StringComparison.OrdinalIgnoreCase))
            {
                if (!req.Parameters.TryGetValue("adapterGuid", out string? ag) || !Guid.TryParse(ag, out _))
                    return (false, null, "ERR_INVALID_ADAPTER", "adapterGuid inválido.");
                if (req.OperationId.Equals("network.dns.apply", StringComparison.OrdinalIgnoreCase))
                {
                    if (!req.Parameters.TryGetValue("servers", out string? srvs) || string.IsNullOrWhiteSpace(srvs))
                        return (false, null, "ERR_MISSING_DNS", "servers obrigatório.");
                    string[] tokens = srvs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (tokens.Length == 0 || tokens.Length > 4)
                        return (false, null, "ERR_INVALID_DNS_IP", "Informe entre 1 e 4 servidores DNS válidos.");
                    foreach (string tk in tokens)
                    {
                        if (!Ignite55Contracts.IsValidCustomDnsIp(tk, out _, out string ipErr))
                            return (false, null, "ERR_INVALID_DNS_IP", $"IP DNS rejeitado ({tk}): {ipErr}");
                    }
                }
            }

            if (req.OperationId.Equals("drivers.package.install", StringComparison.OrdinalIgnoreCase))
            {
                if (!req.Parameters.TryGetValue("infPath", out string? ipath))
                    return (false, null, "ERR_INVALID_INF_PATH", "infPath obrigatório.");
                if (!Ignite55Contracts.ValidateLocalScopePath(ipath, out string pErr))
                    return (false, null, "ERR_INVALID_INF_PATH", $"infPath rejeitado: {pErr}");
            }

        // M-01 & P2-4 fix: prune expired nonces and enforce hard cap (10,000) to prevent O(N) burst scans
        lock (_lock)
        {
            if (_seenNonces.Count > 5_000)
            {
                var cutoff = now.AddSeconds(-BrokerConstants.MaxClockSkewSeconds * 2);
                foreach (string old in _seenNonces.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList())
                {
                    _seenNonces.Remove(old);
                }
                if (_seenNonces.Count >= 10_000)
                {
                    return (false, null, "ERR_RATE_LIMIT", "Limite de taxa de requisições IPC excedido.");
                }
            }
            if (!_seenNonces.TryAdd(req.Nonce, now))
            {
                return (false, null, "ERR_REPLAY", "Replay detectado: nonce já utilizado.");
            }
        }

        return (true, req, "OK", "Requisição validada.");
    }

    public static byte[] SerializeResponse(BrokerResponse response) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response));
}
