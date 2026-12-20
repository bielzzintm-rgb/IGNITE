using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexcore.Core.Contracts;
using Nexcore.Windows.Services;

namespace Ignite.ReleasePublisher;

/// <summary>
/// Official IGNITE Release Manifest Signer, Channel Configurator, and Local Test Update Server.
/// Commands:
///   keygen    --out-dir <dir>
///   configure --repo <owner/repo> --public-key <pub.pem> --channel <dev|stable> --out <config/update_channel.json>
///   sign      --installer <IGNITE_Setup_x64.exe> --version <5.6.0> --sequence <4> --channel <dev|stable>
///             [--repo <owner/repo> --tag <v5.6.0> | --base-url <https://...>]
///             --private-key <priv.pem | env:VAR_NAME> --out-dir <dir> [--notes "..."] [--publisher "CN=IGNITE Project"]
///   serve     --dir <release_dir> [--port 5588]
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        string cmd = args[0].Trim().ToLowerInvariant();
        var opts = ParseArgs(args.Skip(1).ToArray());

        try
        {
            return cmd switch
            {
                "keygen" => RunKeygen(opts),
                "configure" => RunConfigure(opts),
                "sign" => RunSign(opts),
                "serve" => await RunServeAsync(opts),
                _ => Fail($"Comando desconhecido: '{cmd}'. Use keygen, configure, sign ou serve.")
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERRO: {ex.Message}");
            return 1;
        }
    }

    private static int RunKeygen(Dictionary<string, string> opts)
    {
        string outDir = opts.GetValueOrDefault("out-dir", "keys");
        Directory.CreateDirectory(outDir);

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string privPem = ecdsa.ExportPkcs8PrivateKeyPem();
        string pubPem = ecdsa.ExportSubjectPublicKeyInfoPem();

        string privPath = Path.GetFullPath(Path.Combine(outDir, "ignite_manifest_private.pem"));
        string pubPath = Path.GetFullPath(Path.Combine(outDir, "ignite_manifest_public.pem"));

        File.WriteAllText(privPath, privPem, new UTF8Encoding(false));
        File.WriteAllText(pubPath, pubPem, new UTF8Encoding(false));

        Console.WriteLine("Par de chaves ECDSA P-256 gerado com sucesso:");
        Console.WriteLine($"  Chave PRIVADA (NUNCA faça commit! Salve no GitHub Secret IGNITE_MANIFEST_PRIVATE_KEY_PEM): {privPath}");
        Console.WriteLine($"  Chave PÚBLICA (pine em config/update_channel.json): {pubPath}");
        return 0;
    }

    private static int RunConfigure(Dictionary<string, string> opts)
    {
        string repo = Require(opts, "repo").Trim().Trim('/');
        string pubKeyPath = Require(opts, "public-key");
        string channel = opts.GetValueOrDefault("channel", "dev").Trim().ToLowerInvariant();
        string outPath = opts.GetValueOrDefault("out", Path.Combine("config", "update_channel.json"));

        if (!File.Exists(pubKeyPath))
            return Fail($"Chave pública não encontrada: {pubKeyPath}");

        string pubPem = File.ReadAllText(pubKeyPath, Encoding.UTF8).Trim();
        using (var ecdsa = ECDsa.Create())
        {
            ecdsa.ImportFromPem(pubPem);
        }

        string feedUrl = opts.TryGetValue("feed-url", out string? customFeed) && !string.IsNullOrWhiteSpace(customFeed)
            ? customFeed.Trim()
            : $"https://github.com/{repo}/releases/latest/download/manifest.json";

        var payload = new Dictionary<string, object?>
        {
            ["configured"] = true,
            ["channel"] = channel,
            ["github_repository"] = repo,
            ["feed_url"] = feedUrl,
            ["pinned_manifest_key"] = pubPem,
            ["allowed_hosts"] = new[]
            {
                "github.com",
                "objects.githubusercontent.com",
                "release-assets.githubusercontent.com",
                "raw.githubusercontent.com"
            },
            ["allow_unsigned_dev_installer"] = string.Equals(channel, "dev", StringComparison.OrdinalIgnoreCase),
            ["notes"] = $"Canal configurado para GitHub Releases ({repo}) com chave pública ECDSA P-256 pinada."
        };

        string? dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(payload, IndentedJson);
        File.WriteAllText(outPath, json + "\n", new UTF8Encoding(false));

        Console.WriteLine($"Configuração gravada com sucesso em: {Path.GetFullPath(outPath)}");
        Console.WriteLine($"  Feed HTTPS: {feedUrl}");
        Console.WriteLine($"  Canal: {channel}");
        return 0;
    }

    private static int RunSign(Dictionary<string, string> opts)
    {
        string installerPath = Require(opts, "installer");
        string version = Require(opts, "version").Trim();
        int sequence = int.Parse(Require(opts, "sequence"), System.Globalization.CultureInfo.InvariantCulture);
        string channel = opts.GetValueOrDefault("channel", "dev").Trim().ToLowerInvariant();
        string outDir = opts.GetValueOrDefault("out-dir", "dist-release");
        string publisher = opts.GetValueOrDefault("publisher", "CN=IGNITE Project").Trim();
        string notes = opts.GetValueOrDefault("notes", $"IGNITE {version} release.");
        int minOsBuild = int.Parse(opts.GetValueOrDefault("min-os-build", "19044"), System.Globalization.CultureInfo.InvariantCulture);
        int validDays = int.Parse(opts.GetValueOrDefault("valid-days", "180"), System.Globalization.CultureInfo.InvariantCulture);
        string rid = opts.GetValueOrDefault("rid", "win-x64").Trim();

        if (Ignite40Contracts.ParseSemVerStable(version) is null)
            return Fail($"Versão inválida (exigido SemVer X.Y.Z): '{version}'");
        if (!File.Exists(installerPath))
            return Fail($"Instalador não encontrado: {installerPath}");

        string assetName = Path.GetFileName(installerPath);
        string assetUrl;
        if (opts.TryGetValue("base-url", out string? baseUrl) && !string.IsNullOrWhiteSpace(baseUrl))
        {
            assetUrl = $"{baseUrl.TrimEnd('/')}/{assetName}";
        }
        else
        {
            string repo = Require(opts, "repo").Trim().Trim('/');
            string tag = opts.GetValueOrDefault("tag", $"v{version}").Trim();
            assetUrl = $"https://github.com/{repo}/releases/download/{tag}/{assetName}";
        }

        string privKeySpec = Require(opts, "private-key");
        string privPem = privKeySpec.StartsWith("env:", StringComparison.OrdinalIgnoreCase)
            ? Environment.GetEnvironmentVariable(privKeySpec[4..]) ?? throw new InvalidOperationException($"Variável de ambiente '{privKeySpec[4..]}' ausente.")
            : File.ReadAllText(privKeySpec, Encoding.UTF8);

        byte[] installerBytes = File.ReadAllBytes(installerPath);
        string sha256 = Convert.ToHexString(SHA256.HashData(installerBytes)).ToLowerInvariant();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        var manifestObj = new Dictionary<string, object?>
        {
            ["schema"] = 1,
            ["version"] = version,
            ["sequence"] = sequence,
            ["channel"] = channel,
            ["rid"] = rid,
            ["min_os_build"] = minOsBuild,
            ["issued_utc"] = now.AddMinutes(-2).ToString("O"),
            ["expires_utc"] = now.AddDays(Math.Clamp(validDays, 7, 365)).ToString("O"),
            ["asset_name"] = assetName,
            ["asset_url"] = assetUrl,
            ["asset_size"] = installerBytes.LongLength,
            ["asset_sha256"] = sha256,
            ["publisher_policy"] = publisher,
            ["example_only"] = false,
            ["release_notes"] = notes
        };

        string manifestJson = JsonSerializer.Serialize(manifestObj, IndentedJson) + "\n";
        byte[] manifestBytes = Encoding.UTF8.GetBytes(manifestJson);

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privPem);
        byte[] sig = ecdsa.SignData(manifestBytes, HashAlgorithmName.SHA256);
        string sigB64 = Convert.ToBase64String(sig);
        string pubPem = ecdsa.ExportSubjectPublicKeyInfoPem();

        // Self-verify using the exact AppUpdaterService validator!
        if (!AppUpdaterService.VerifyDetachedSignature(manifestBytes, sigB64, pubPem))
            return Fail("Falha na auto-verificação criptográfica da assinatura gerada.");

        Directory.CreateDirectory(outDir);
        string manifestOut = Path.Combine(outDir, "manifest.json");
        string sigOut = Path.Combine(outDir, "manifest.json.sig");
        File.WriteAllBytes(manifestOut, manifestBytes);
        File.WriteAllText(sigOut, sigB64 + "\n", new UTF8Encoding(false));

        Console.WriteLine("Manifesto assinado e auto-verificado com sucesso:");
        Console.WriteLine($"  Manifesto: {Path.GetFullPath(manifestOut)}");
        Console.WriteLine($"  Assinatura: {Path.GetFullPath(sigOut)}");
        Console.WriteLine($"  Asset URL: {assetUrl}");
        Console.WriteLine($"  SHA-256:   {sha256}");
        Console.WriteLine($"  Tamanho:   {installerBytes.LongLength} bytes");
        return 0;
    }

    private static async Task<int> RunServeAsync(Dictionary<string, string> opts)
    {
        string dir = Path.GetFullPath(Require(opts, "dir"));
        int port = int.Parse(opts.GetValueOrDefault("port", "5588"), System.Globalization.CultureInfo.InvariantCulture);
        if (!Directory.Exists(dir))
            return Fail($"Diretório não encontrado: {dir}");

        using var listener = new HttpListener();
        string prefix = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(prefix);
        listener.Start();

        Console.WriteLine($"Servidor local de testes IGNITE Update ativo em {prefix} (Ctrl+C para encerrar)");
        Console.WriteLine($"  Servindo arquivos estáticos de: {dir}");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); listener.Stop(); };

        while (!cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }

            _ = Task.Run(async () =>
            {
                try
                {
                    string rel = (ctx.Request.Url?.AbsolutePath ?? "/").TrimStart('/');
                    if (string.IsNullOrWhiteSpace(rel) || rel.Contains("..") || rel.Contains('\\') || rel.Contains('/'))
                    {
                        ctx.Response.StatusCode = 404;
                        ctx.Response.Close();
                        return;
                    }

                    string file = Path.GetFullPath(Path.Combine(dir, rel));
                    if (!file.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                    {
                        ctx.Response.StatusCode = 404;
                        ctx.Response.Close();
                        return;
                    }

                    var fi = new FileInfo(file);
                    ctx.Response.ContentType = rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                        ? "application/json; charset=utf-8"
                        : rel.EndsWith(".sig", StringComparison.OrdinalIgnoreCase)
                            ? "text/plain; charset=utf-8"
                            : "application/octet-stream";
                    ctx.Response.ContentLength64 = fi.Length;
                    await using var fs = File.OpenRead(file);
                    await fs.CopyToAsync(ctx.Response.OutputStream);
                    ctx.Response.Close();
                    Console.WriteLine($"[200] GET /{rel} ({fi.Length} bytes)");
                }
                catch
                {
                    try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
                }
            });
        }
        return 0;
    }

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length)
            {
                dict[args[i][2..]] = args[i + 1];
                i++;
            }
        }
        return dict;
    }

    private static string Require(Dictionary<string, string> opts, string key) =>
        opts.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v)
            ? v
            : throw new ArgumentException($"Parâmetro obrigatório ausente: --{key}");

    private static int Fail(string msg)
    {
        Console.Error.WriteLine($"ERRO: {msg}");
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Ignite.ReleasePublisher — Assinador ECDSA P-256 e servidor local para atualizações IGNITE");
        Console.WriteLine("  keygen    --out-dir <pasta>");
        Console.WriteLine("  configure --repo <usuario/repo> --public-key <pub.pem> --channel <dev|stable> --out <config/update_channel.json>");
        Console.WriteLine("  sign      --installer <IGNITE_Setup_x64.exe> --version <X.Y.Z> --sequence <N> --channel <dev|stable> --repo <usuario/repo> --tag <vX.Y.Z> --private-key <priv.pem|env:VAR> --out-dir <pasta>");
        Console.WriteLine("  serve     --dir <pasta> [--port 5588]");
    }
}
