using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Ample.Playback.Host.Protocol;

namespace Ample.Playback.HostApp;

/// <summary>
/// The named pipe the plugin connects to, one instance per connection. Only this user may open it (no one over the network), the first instance is
/// made with FIRST_PIPE_INSTANCE (a pipe someone made before under the random name makes the host stop), and a client must be the player process that
/// started the host (<c>--client-pid</c>): any other is closed before a byte is read.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class PipeListener : IConnectionSource
{
    private const int MaxInstances = 32;
    private readonly string name;
    private readonly int clientPid;
    private readonly Action<string> log;
    private bool first = true;

    internal PipeListener(string name, int clientPid, Action<string> log)
    {
        this.name = name;
        this.clientPid = clientPid;
        this.log = log;
    }

    public async Task<Stream?> AcceptAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream pipe = Create();
            try
            {
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
            }
            catch
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) && pid == (uint)clientPid) return pipe;
            log("a connection from another process was refused");
            await pipe.DisposeAsync().ConfigureAwait(false);
        }

        return null;
    }

    public void Dispose()
    {
    }

    private NamedPipeServerStream Create()
    {
        PipeSecurity security = new();
        SecurityIdentifier me = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("no user");
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        PipeOptions options = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        first = false;
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, MaxInstances, PipeTransmissionMode.Byte, options, 1 << 16, 1 << 16, security);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId);
}
