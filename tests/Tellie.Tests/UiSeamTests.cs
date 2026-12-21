using Tellie.App.Infrastructure;

namespace Tellie.Tests;

[CollectionDefinition("Ui", DisableParallelization = true)]
public sealed class UiCollection { }

[Collection("Ui")]
public sealed class UiSeamTests : IDisposable
{
    private sealed class FakeUi : IUiThread
    {
        public int Posts;
        public bool CheckAccess() => false;
        public void Post(Action a) { Interlocked.Increment(ref Posts); a(); }
    }

    private sealed class FakeDialogs : IDialogHost
    {
        public string? Last;
        public bool Confirm(string title, string message, string yes, string no) { Last = "confirm:" + title; return true; }
        public void Message(string title, string message) => Last = "message:" + title;
        public string? Prompt(string title, string message, string initial, bool secret, string ok) { Last = "prompt:" + title; return "typed"; }
        public string? PickFolder(string title, string? initial) => "/folder";
        public string? OpenFile(string title, string filter) => "/open";
        public string? SaveFile(string title, string filter, string fileName) => "/save/" + fileName;
    }

    public UiSeamTests() { Ui.Backend = null; Dialogs.Host = null; }
    public void Dispose() { Ui.Backend = null; Dialogs.Host = null; }

    [Fact]
    public void Post_without_backend_runs_inline()
    {
        var ran = false;
        Ui.Post(() => ran = true);
        Assert.True(ran);
    }

    [Fact]
    public async Task RunAsync_without_backend_runs_inline_and_completes()
    {
        var ran = false;
        await Ui.RunAsync(() => ran = true);
        Assert.True(ran);
    }

    [Fact]
    public void Post_uses_the_backend_when_set()
    {
        var fake = new FakeUi();
        Ui.Backend = fake;
        var ran = false;
        Ui.Post(() => ran = true);
        Assert.True(ran);
        Assert.Equal(1, fake.Posts);
    }

    [Fact]
    public async Task Timer_ticks_through_the_backend()
    {
        var fake = new FakeUi();
        Ui.Backend = fake;
        var ticks = 0;
        using var timer = new UiTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => Interlocked.Increment(ref ticks);
        timer.Start();
        Assert.True(timer.IsEnabled);
        for (var i = 0; i < 100 && Volatile.Read(ref ticks) < 3; i++) await Task.Delay(20);
        Assert.True(ticks >= 3, "expected at least 3 ticks, got " + ticks);
        Assert.True(fake.Posts >= 3);
    }

    [Fact]
    public async Task Timer_stop_inside_tick_does_not_tick_again()
    {
        var ticks = 0;
        using var timer = new UiTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { Interlocked.Increment(ref ticks); timer.Stop(); };
        timer.Start();
        await Task.Delay(300);
        Assert.Equal(1, ticks);
        Assert.False(timer.IsEnabled);
    }

    [Fact]
    public async Task Timer_dispose_stops_ticks()
    {
        var ticks = 0;
        var timer = new UiTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => Interlocked.Increment(ref ticks);
        timer.Start();
        await Task.Delay(100);
        timer.Dispose();
        var seen = Volatile.Read(ref ticks);
        await Task.Delay(150);
        Assert.Equal(seen, Volatile.Read(ref ticks));
    }

    [Fact]
    public void Dialogs_without_host_confirm_false_prompt_null()
    {
        Assert.False(Dialogs.Confirm("t", "m"));
        Assert.Null(Dialogs.Prompt("t", "m"));
        Assert.Null(Dialogs.PickFolder("t"));
        Dialogs.Message("t", "m"); // must not throw
    }

    [Fact]
    public void Dialogs_delegate_to_host()
    {
        var host = new FakeDialogs();
        Dialogs.Host = host;
        Assert.True(Dialogs.Confirm("Delete", "sure?"));
        Assert.Equal("confirm:Delete", host.Last);
        Assert.Equal("typed", Dialogs.Prompt("Name", "?"));
        Assert.Equal("/save/a.txt", Dialogs.SaveFile("Save", "*.txt", "a.txt"));
    }
}

[Collection("Ui")]
public sealed class UiTimerBusyTests : IDisposable
{
    private sealed class HoldingUi : IUiThread
    {
        public readonly Queue<Action> Queue = new();
        public bool CheckAccess() => false;
        public void Post(Action a) { lock (Queue) Queue.Enqueue(a); }
        public int Count { get { lock (Queue) return Queue.Count; } }
    }

    public void Dispose() => Ui.Backend = null;

    [Fact]
    public async Task A_busy_ui_thread_gets_one_pending_tick_not_a_pile()
    {
        var ui = new HoldingUi();
        Ui.Backend = ui;
        using var timer = new UiTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { };
        timer.Start();
        await Task.Delay(300); // the "UI thread" never gets to run anything meanwhile
        Assert.True(ui.Count <= 1, "ticks piled up: " + ui.Count);
    }
}
