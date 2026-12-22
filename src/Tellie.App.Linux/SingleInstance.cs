using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Tellie.App.Linux;

/// <summary>
/// One Tellie for each data folder. The first holds a lock on a file in it and listens on a socket; a second one asks it to
/// come to the front and leaves.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly FileStream _lock;
    private readonly Socket? _listener;
    private readonly string _socket;
    private readonly object _gate = new();
    private Action? _show;
    private bool _asked;

    private SingleInstance(FileStream @lock, string socket)
    {
        (_lock, _socket) = (@lock, socket);
        try
        {
            File.Delete(socket); // left behind by one that was killed; the lock shows nothing is listening on it
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(socket));
            _listener.Listen(4);
            new Thread(Listen) { IsBackground = true, Name = "Single instance" }.Start();
        }
        catch (Exception e) when (e is SocketException or IOException or ArgumentException or UnauthorizedAccessException) { _listener?.Dispose(); _listener = null; }
    }

    /// <summary>Null when a Tellie with this data folder is already running; it has been asked to show itself.</summary>
    public static SingleInstance? TryTake(string folder)
    {
        Directory.CreateDirectory(folder);
        var socket = SocketPath(folder);
        try
        {
            return new SingleInstance(new FileStream(Path.Combine(folder, "tellie.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None), socket);
        }
        catch (IOException)
        {
            Ask(socket);
            return null;
        }
    }

    /// <summary>What to do when a second one asks. One that asked before this was set is not lost.</summary>
    public void OnShowRequested(Action show)
    {
        bool now;
        lock (_gate) { _show = show; now = _asked; _asked = false; }
        if (now) show();
    }

    private static string SocketPath(string folder)
    {
        var run = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } x && Directory.Exists(x) ? x : Path.GetTempPath();
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder))), 0, 6);
        return Path.Combine(run, $"tellie-{Environment.UserName}-{name}.sock");
    }

    private static void Ask(string socket)
    {
        // The first may still be starting: it takes the lock before it listens.
        for (var i = 0; i < 10; i++)
        {
            try
            {
                using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                s.Connect(new UnixDomainSocketEndPoint(socket));
                s.Send(new byte[] { 1 });
                return;
            }
            catch (Exception e) when (e is SocketException or ArgumentException) { Thread.Sleep(200); }
        }
    }

    private void Listen()
    {
        while (true)
        {
            try
            {
                using var asker = _listener!.Accept();
                Action? show;
                lock (_gate) { show = _show; if (show == null) _asked = true; }
                show?.Invoke();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
        }
    }

    public void Dispose()
    {
        _listener?.Dispose();
        try { File.Delete(_socket); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _lock.Dispose();
    }
}
