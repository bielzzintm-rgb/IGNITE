using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Nexcore.AdminBroker;

/// <summary>
/// Local-only Named Pipe server restricted by Windows ACL to the current user SID (no remote clients, no Everyone/Authenticated Users).
/// </summary>
public sealed class BrokerPipeServer
{
    private readonly string _pipeName;
    private readonly BrokerRequestValidator _validator;
    private readonly Func<BrokerRequest, CancellationToken, Task<BrokerResponse>> _handler;

    public BrokerPipeServer(
        string pipeName,
        BrokerRequestValidator validator,
        Func<BrokerRequest, CancellationToken, Task<BrokerResponse>> handler)
    {
        _pipeName = pipeName;
        _validator = validator;
        _handler = handler;
    }

    public async Task RunSingleRequestAsync(CancellationToken cancellationToken)
    {
        var security = new PipeSecurity();
        var currentSid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Unable to determine current user SID.");

        // M-01 hardening: explicit Deny ACE for NetworkSid + Allow only current user SID
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(
            currentSid,
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        using var server = NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Message,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
            inBufferSize: BrokerConstants.MaxPayloadBytes,
            outBufferSize: BrokerConstants.MaxPayloadBytes,
            security);

        await server.WaitForConnectionAsync(cancellationToken);

        using var ms = new MemoryStream();
        byte[] buffer = new byte[4096];
        int totalRead = 0;

        while (true)
        {
            int read = await server.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (read == 0) break;
            totalRead += read;
            if (totalRead > BrokerConstants.MaxPayloadBytes + 1)
            {
                var oversizeResp = new BrokerResponse(false, "ERR_OVERSIZE", "Payload excede o limite de segurança.", Guid.Empty, null, DateTimeOffset.UtcNow);
                byte[] outBytes = BrokerRequestValidator.SerializeResponse(oversizeResp);
                await server.WriteAsync(outBytes, cancellationToken);
                await server.FlushAsync(cancellationToken);
                return;
            }
            ms.Write(buffer, 0, read);
            if (server.IsMessageComplete) break;
        }

        var (valid, request, code, message) = _validator.ValidateRawPayload(ms.ToArray());
        BrokerResponse response;
        if (!valid || request is null)
        {
            response = new BrokerResponse(false, code, message, Guid.Empty, null, DateTimeOffset.UtcNow);
        }
        else
        {
            response = await _handler(request, cancellationToken);
        }

        byte[] payload = BrokerRequestValidator.SerializeResponse(response);
        await server.WriteAsync(payload, cancellationToken);
        await server.FlushAsync(cancellationToken);
    }
}
