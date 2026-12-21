namespace Tellie.App.Infrastructure;

/// <summary>A repeating timer whose <see cref="Tick"/> arrives on the UI thread, whichever toolkit that is.</summary>
public sealed class UiTimer : IDisposable
{
    private readonly object _gate = new();
    private Timer? _timer;
    private int _generation;

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(1);
    public bool IsEnabled { get; private set; }
    public event EventHandler? Tick;

    public void Start()
    {
        lock (_gate)
        {
            if (IsEnabled) return;
            IsEnabled = true;
            var generation = ++_generation;
            _timer = new Timer(_ => Ui.Post(() => { if (IsEnabled && generation == _generation) Tick?.Invoke(this, EventArgs.Empty); }), null, Interval, Interval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            IsEnabled = false;
            _generation++; // a tick already queued is dropped when it reaches the UI thread
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void Dispose() => Stop();
}
