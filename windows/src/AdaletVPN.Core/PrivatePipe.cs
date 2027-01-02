using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AdaletVPN.Core;

public static class PrivatePipe
{
    // PipeOptions.CurrentUserOnly also checks elevation on .NET 10. The UI and
    // tunnel worker intentionally have different integrity levels, so grant
    // access to the exact user SID rather than the token's owner/group SID.
    public static NamedPipeServerStream CreateServer(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new VpnException("ipc");
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 65536, 65536, security);
    }

    public static void ValidateServerUser(NamedPipeClientStream pipe)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        if (identity.User is null || !identity.User.Equals(owner)) throw new VpnException("ipc");
    }
}
