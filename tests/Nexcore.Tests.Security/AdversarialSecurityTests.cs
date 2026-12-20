using System.Text;
using System.Text.Json;
using Nexcore.AdminBroker;
using Nexcore.Core.Contracts;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Security;

[Trait("Category", "ReadOnly")]
public sealed class AdversarialSecurityTests
{
    private const string ValidSid = "S-1-5-21-1000-2000-3000-1001";

    [Fact]
    public void BrokerValidator_RejectsOversizeMalformedUnknownReplayExpiredAndSidSpoof()
    {
        var validator = new BrokerRequestValidator(ValidSid);

        // 1. Empty payload
        Assert.False(validator.ValidateRawPayload([]).Valid);

        // 2. Oversize payload (>32 KiB)
        byte[] oversize = new byte[BrokerConstants.MaxPayloadBytes + 10];
        Array.Fill(oversize, (byte)'a');
        var ovRes = validator.ValidateRawPayload(oversize);
        Assert.False(ovRes.Valid);
        Assert.Equal("ERR_OVERSIZE", ovRes.ErrorCode);

        // 3. Malformed JSON
        var malRes = validator.ValidateRawPayload(Encoding.UTF8.GetBytes("{not-valid-json"));
        Assert.False(malRes.Valid);
        Assert.Equal("ERR_MALFORMED_JSON", malRes.ErrorCode);

        // 4. Unknown / arbitrary shell operation
        var shellReq = new BrokerRequest(1, "shell.exec", "nonce-0000000000000001", Guid.NewGuid(), DateTimeOffset.UtcNow, ValidSid, false,
            new() { ["command"] = "powershell -c whoami" });
        var shRes = validator.ValidateRequest(shellReq);
        Assert.False(shRes.Valid);
        Assert.Equal("ERR_NOT_ALLOWLISTED", shRes.ErrorCode);

        // 5. Forbidden parameter inside allowlisted operation
        var injReq = new BrokerRequest(1, "broker.ping", "nonce-0000000000000002", Guid.NewGuid(), DateTimeOffset.UtcNow, ValidSid, true,
            new() { ["powershell"] = "Start-Process calc" });
        var injRes = validator.ValidateRequest(injReq);
        Assert.False(injRes.Valid);
        Assert.Equal("ERR_FORBIDDEN_PARAM", injRes.ErrorCode);

        // 6. SID spoofing
        var spoofReq = new BrokerRequest(1, "broker.ping", "nonce-0000000000000003", Guid.NewGuid(), DateTimeOffset.UtcNow, "S-1-5-21-9999-9999-9999-500", true, new());
        Assert.Equal("ERR_SID_MISMATCH", validator.ValidateRequest(spoofReq).ErrorCode);

        // 7. Expired request (>60s)
        var oldReq = new BrokerRequest(1, "broker.ping", "nonce-0000000000000004", Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-5), ValidSid, true, new());
        Assert.Equal("ERR_EXPIRED", validator.ValidateRequest(oldReq).ErrorCode);

        // 8. Path traversal in storage.temp.confirmed
        var travReq = new BrokerRequest(1, "storage.temp.confirmed", "nonce-0000000000000005", Guid.NewGuid(), DateTimeOffset.UtcNow, ValidSid, true,
            new() { ["targetPath"] = @"C:\Windows\System32\..\System32\cmd.exe" });
        Assert.Equal("ERR_UNSAFE_PATH", validator.ValidateRequest(travReq).ErrorCode);

        // 9. Valid request followed by exact Replay attack
        var goodReq = new BrokerRequest(1, "broker.ping", "nonce-unique-replay-9999", Guid.NewGuid(), DateTimeOffset.UtcNow, ValidSid, true, new());
        Assert.True(validator.ValidateRequest(goodReq).Valid);
        var replay = validator.ValidateRequest(goodReq);
        Assert.False(replay.Valid);
        Assert.Equal("ERR_REPLAY", replay.ErrorCode);
    }

    [Fact]
    public void StorageCleanup_BlocksPathTraversalAndToctouModification()
    {
        string isolatedRoot = Path.Combine(Path.GetTempPath(), $"nexcore_sec_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(isolatedRoot);
        try
        {
            string fileA = Path.Combine(isolatedRoot, "safe.tmp");
            string fileB = Path.Combine(isolatedRoot, "toctou.tmp");
            File.WriteAllText(fileA, "hello");
            File.WriteAllText(fileB, "initial");

            var svc = new StorageCleanupService();
            var scan = svc.ScanEligibleTempFiles([isolatedRoot]);
            Assert.Equal(2, scan.EligibleCount);

            // Mutate fileB AFTER preview (simulating TOCTOU race)
            File.WriteAllText(fileB, "tampered-longer-content-after-preview");

            // Add a forged traversal candidate outside isolatedRoot
            var forged = new TempCleanupCandidate(@"C:\Windows\win.ini", "Forged", 10, DateTimeOffset.UtcNow, false, false, true, "Forged");
            var toDelete = scan.Items.Append(forged).ToList();

            var outcome = svc.DeleteConfirmedFiles(toDelete, [isolatedRoot]);
            Assert.Equal(1, outcome.DeletedCount); // Only unmodified fileA deleted
            Assert.False(File.Exists(fileA));
            Assert.True(File.Exists(fileB)); // TOCTOU file preserved!
            Assert.Contains(outcome.Notes, n => n.Contains("TOCTOU", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(outcome.Notes, n => n.Contains("traversal", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(isolatedRoot)) Directory.Delete(isolatedRoot, recursive: true);
        }
    }

    [Fact]
    public void AppUninstallReview_BlocksWebView2AndEnforcesEdgeModifyOnly()
    {
        var webView = new InstalledAppInfo("win32:wv2", "Microsoft Edge WebView2 Runtime", "Microsoft", "130", "Máquina", "Win32",
            true, false, AppRemovalState.Protected, "Sistema/Runtime", "Protegido");
        var wvReview = AppInventoryService.BuildUninstallReview(webView);
        Assert.False(wvReview.CanProceedWhenApproved);

        var edgeLocked = new InstalledAppInfo("win32:edge", "Microsoft Edge", "Microsoft", "130", "Máquina", "Win32",
            false, false, AppRemovalState.ModifyOnly, "Aplicativo", "Somente modificar");
        var edgeReview = AppInventoryService.BuildUninstallReview(edgeLocked);
        Assert.False(edgeReview.CanProceedWhenApproved);
        Assert.Equal("Somente modificar", edgeReview.EligibilityLabel);
    }
}
