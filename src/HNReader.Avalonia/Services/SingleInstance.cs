using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HNReader.Avalonia.Services;

/// <summary>
/// Keeps one HN Reader per user. The app lives on in the tray after its window closes, so
/// launching it again from Start must bring that copy forward rather than start another.
/// The first instance holds a named mutex and listens on a named pipe; later launches
/// send it "show" and exit.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string ShowCommand = "show";

    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();

    private SingleInstance(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    /// <summary>
    /// Returns the instance guard when this process is the first, or null after asking the
    /// running copy to show itself.
    /// </summary>
    public static SingleInstance? TryAcquire()
    {
        var id = InstanceId();
        var mutex = new Mutex(initiallyOwned: true, @"Local\HNReader-" + id, out var createdNew);
        if (createdNew) return new SingleInstance(mutex, "HNReader-" + id);

        mutex.Dispose();
        SignalExisting("HNReader-" + id);
        return null;
    }

    /// <summary>Calls <paramref name="onShow"/> (on a background thread) whenever another launch asks.</summary>
    public void Listen(Action onShow) => _ = Task.Run(() => ListenLoopAsync(onShow, _cts.Token));

    private async Task ListenLoopAsync(Action onShow, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);

                using var reader = new StreamReader(server, Encoding.UTF8);
                var message = await reader.ReadLineAsync(token).ConfigureAwait(false);
                if (message == ShowCommand) onShow();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // A broken client connection must not stop the listener.
                await Task.Delay(250, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static void SignalExisting(string pipeName)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect(2000);
            using var writer = new StreamWriter(client, Encoding.UTF8) { AutoFlush = true };
            writer.WriteLine(ShowCommand);
        }
        catch
        {
            // The other copy is starting up or shutting down; nothing more to do.
        }
    }

    // The mutex is per session (Local\) but pipe names are machine-wide, so the name carries
    // the user and the session: the same user signed in twice (e.g. over Remote Desktop) gets
    // one copy per session, each with its own pipe. Hashed to keep it short and plain.
    private static string InstanceId()
    {
        var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{Environment.UserDomainName}\\{Environment.UserName}#{session}"));
        return Convert.ToHexString(hash, 0, 8);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _mutex.ReleaseMutex(); } catch { /* not owned on this thread */ }
        _mutex.Dispose();
        _cts.Dispose();
    }
}
