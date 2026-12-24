using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ample.Setup
{
    /// <summary>
    /// How the elevated copy of the wizard tells its progress to the wizard that started it: a pipe that the wizard makes. A file in the temporary folder did this
    /// before; every program of the person could put a link in its place, and the elevated copy then wrote into the file behind it (security finding 179).
    /// Through a pipe nothing is written on the disk. Another program can at most show wrong texts: whether a step worked is the exit code.
    /// </summary>
    internal static class ProgressPipe
    {
        private const string Prefix = "ample-setup-";
        private const int MaxLine = 4096;

        /// <summary>A new name: <c>ample-setup-</c> and 32 hexadecimal digits.</summary>
        internal static string NewName() { return Prefix + Guid.NewGuid().ToString("N"); }

        /// <summary>True for a name that <see cref="NewName"/> makes; never a path or a pipe on another computer.</summary>
        internal static bool IsName(string name)
        {
            if (name == null || name.Length != Prefix.Length + 32 || !name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            foreach (char c in name.Substring(Prefix.Length))
            {
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) return false;
            }

            return true;
        }

        /// <summary>Makes the pipe at once and gives every line to <paramref name="line"/>, until the other side closes it or <paramref name="stop"/> is set.</summary>
        internal static Task Listen(string name, Action<string> line, CancellationToken stop)
        {
            NamedPipeServerStream server = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            return Task.Run(async () =>
            {
                using (server)
                {
                    try
                    {
                        await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                        byte[] buffer = new byte[MaxLine];
                        MemoryStream current = new MemoryStream();
                        int count;
                        while ((count = await server.ReadAsync(buffer, 0, buffer.Length, stop).ConfigureAwait(false)) > 0)
                        {
                            for (int i = 0; i < count; i++)
                            {
                                if (buffer[i] != '\n') { if (current.Length < MaxLine) current.WriteByte(buffer[i]); continue; }
                                line(Encoding.UTF8.GetString(current.ToArray()));
                                current.SetLength(0);
                            }
                        }
                    }
                    catch (OperationCanceledException) { /* the elevated copy is gone */ }
                    catch (IOException) { /* the pipe broke: the exit code says the rest */ }
                }
            });
        }

        /// <summary>The side of the elevated copy. A pipe that is not there, or that nobody reads, never holds the step up: then it runs without telling.</summary>
        internal sealed class Writer : IDisposable
        {
            private readonly int patience;
            private NamedPipeClientStream pipe;

            internal Writer(string name, int patience = 3000)
            {
                this.patience = patience;
                // anonymous: the other side learns nothing of this account and cannot act as an administrator
                NamedPipeClientStream made = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
                try { made.Connect(patience); pipe = made; }
                catch (Exception e) when (e is TimeoutException || e is IOException || e is UnauthorizedAccessException) { made.Dispose(); }
            }

            internal void Line(string text)
            {
                if (pipe == null) return;
                byte[] bytes = Encoding.UTF8.GetBytes(text.Replace('\r', ' ').Replace('\n', ' ') + "\n");
                try
                {
                    if (pipe.WriteAsync(bytes, 0, bytes.Length).Wait(patience)) return;
                }
                catch (AggregateException) { /* the wizard is gone */ }
                catch (IOException) { /* the same */ }
                catch (ObjectDisposedException) { /* the same */ }

                Dispose();
            }

            public void Dispose()
            {
                NamedPipeClientStream old = pipe;
                pipe = null;
                if (old != null) old.Dispose();
            }
        }
    }
}
