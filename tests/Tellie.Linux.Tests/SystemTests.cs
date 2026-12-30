using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Tellie.App.Linux;
using Tellie.Data.Services;
using Xunit;

namespace Tellie.Linux.Tests;

public sealed class SystemTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tellie-system").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    [Fact]
    public void A_second_copy_asks_the_first_to_show_itself()
    {
        using var first = SingleInstance.TryTake(_dir);
        Assert.NotNull(first);
        var asked = new ManualResetEventSlim();
        first!.OnShowRequested(asked.Set);
        Assert.Null(SingleInstance.TryTake(_dir));
        Assert.True(asked.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Once_the_first_has_gone_the_next_one_starts()
    {
        SingleInstance.TryTake(_dir)!.Dispose();
        using var next = SingleInstance.TryTake(_dir);
        Assert.NotNull(next);
    }

    [Theory]
    [InlineData("0.2.0", "0.1.9", 1)]
    [InlineData("1.1", "1.0.30", 1)]
    [InlineData("1.2", "1.1", 1)]
    [InlineData("0.1.0", "0.1.0-test4", 1)]
    [InlineData("0.1.0-test10", "0.1.0-test2", 1)]
    [InlineData("0.1.0", "0.1.0", 0)]
    [InlineData("0.1.0-test1", "0.2.0", -1)]
    public void Versions_are_compared_as_numbers(string a, string b, int expected) => Assert.Equal(expected, Math.Sign(LinuxUpdater.Compare(a, b)));

    private sealed class Fake : HttpMessageHandler
    {
        public string Releases = "[]";
        public byte[] File = Array.Empty<byte>();
        public int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var list = request.RequestUri!.Host == "api.github.com";
            if (!list) Downloads++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = list ? new StringContent(Releases) : new ByteArrayContent(File) });
        }
    }

    private static string Release(string tag, byte[] content, string? digest = null) =>
        $$"""{"tag_name":"{{tag}}","draft":false,"assets":[{"name":"Tellie-x86_64.AppImage","digest":"sha256:{{digest ?? Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant()}}","browser_download_url":"https://example.invalid/{{tag}}"}]}""";

    private (string File, Fake Fake, LinuxUpdater Updater) Installed()
    {
        var file = Path.Combine(_dir, "Tellie.AppImage");
        File.WriteAllText(file, "old");
        var fake = new Fake { File = Encoding.UTF8.GetBytes("new") };
        return (file, fake, new LinuxUpdater(new HttpClient(fake)));
    }

    [Fact]
    public async Task A_newer_release_replaces_the_AppImage()
    {
        var (file, fake, updater) = Installed();
        fake.Releases = $"[{Release("v9.0.0", fake.File)},{Release("linux-latest", fake.File)},{Release("linux-v0.2.0", fake.File)}]";
        Assert.Equal("0.2.0", await updater.UpdateAsync(file, "0.1.0"));
        Assert.Equal("new", File.ReadAllText(file));
        Assert.False(File.Exists(file + ".new"));
    }

    [Fact]
    public async Task A_download_that_does_not_match_its_checksum_is_thrown_away()
    {
        var (file, fake, updater) = Installed();
        fake.Releases = $"[{Release("linux-v0.2.0", fake.File, new string('0', 64))}]";
        Assert.Null(await updater.UpdateAsync(file, "0.1.0"));
        Assert.Equal("old", File.ReadAllText(file));
        Assert.False(File.Exists(file + ".new"));
    }

    [Theory]
    [InlineData("linux-v0.1.0", "0.1.0")]       // the same
    [InlineData("linux-v0.2.0-test1", "0.1.0")] // a test build is not offered to a released copy
    public async Task Nothing_is_downloaded_when_there_is_nothing_newer(string tag, string current)
    {
        var (file, fake, updater) = Installed();
        fake.Releases = $"[{Release(tag, fake.File)}]";
        Assert.Null(await updater.UpdateAsync(file, current));
        Assert.Equal(0, fake.Downloads);
    }

    private sealed class Ring : IKeyring
    {
        public readonly Dictionary<string, string> Kept = new();
        public bool Locked;
        public string? Load(string name) => !Locked && Kept.TryGetValue(name, out var v) ? v : null;
        public bool Save(string name, string secret) { if (Locked) return false; Kept[name] = secret; return true; }
    }

    private string KeyFile => Path.Combine(_dir, "login.key");

    [Fact]
    public void The_key_goes_to_the_keyring_and_no_key_file_is_written()
    {
        var ring = new Ring();
        var saved = new FileKeyProtector(KeyFile, ring).Protect("secret");
        Assert.False(File.Exists(KeyFile));
        Assert.Single(ring.Kept);
        Assert.Equal("secret", new FileKeyProtector(KeyFile, ring).Unprotect(saved));
    }

    [Fact]
    public void A_locked_keyring_is_reported_and_no_new_key_is_made()
    {
        var ring = new Ring();
        var saved = new FileKeyProtector(KeyFile, ring).Protect("secret");
        ring.Locked = true;
        Assert.Throws<CryptographicException>(() => new FileKeyProtector(KeyFile, ring).Unprotect(saved));
        Assert.False(File.Exists(KeyFile));
        ring.Locked = false;
        Assert.Equal("secret", new FileKeyProtector(KeyFile, ring).Unprotect(saved));
    }

    [Fact]
    public void With_no_keyring_the_key_is_kept_in_a_file_and_stays_there()
    {
        var saved = new FileKeyProtector(KeyFile, new Ring { Locked = true }).Protect("secret");
        Assert.True(File.Exists(KeyFile));
        var later = new Ring();
        Assert.Equal("secret", new FileKeyProtector(KeyFile, later).Unprotect(saved));
        Assert.Empty(later.Kept);
    }

    [Fact]
    public void The_start_up_entry_quotes_the_path_twice_over()
    {
        var entry = LinuxDesktop.AutostartEntry("/home/a b/$x/100%/Tellie.AppImage");
        Assert.Contains("""Exec="/home/a b/\\$x/100%%/Tellie.AppImage" """.TrimEnd() + "\n", entry);
        Assert.StartsWith("[Desktop Entry]\n", entry);
    }

    private static (Window Window, ScrollViewer Scroll, Func<int> Clicks) Tall()
    {
        var clicks = 0;
        var list = new StackPanel();
        for (var i = 0; i < 30; i++)
        {
            var b = new Button { Content = "Line " + i, Height = 40, Width = 200 };
            b.Click += (_, _) => clicks++;
            list.Children.Add(b);
        }
        var scroll = new ScrollViewer { Content = list };
        var window = new Window { Width = 300, Height = 300, Content = scroll };
        DragScroll.Install(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, scroll, () => clicks);
    }

    [AvaloniaFact]
    public void Pulling_a_list_moves_it_without_pressing_the_button_under_the_pointer()
    {
        var (window, scroll, clicks) = Tall();
        window.MouseDown(new Point(50, 200), MouseButton.Left);
        window.MouseMove(new Point(50, 150), RawInputModifiers.LeftMouseButton);
        window.MouseMove(new Point(50, 80), RawInputModifiers.LeftMouseButton);
        window.MouseUp(new Point(50, 80), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(scroll.Offset.Y > 40, "offset " + scroll.Offset.Y);
        Assert.Equal(0, clicks());
        window.Close();
    }

    [AvaloniaFact]
    public void An_ordinary_click_still_presses()
    {
        var (window, scroll, clicks) = Tall();
        window.MouseDown(new Point(50, 100), MouseButton.Left);
        window.MouseMove(new Point(52, 104), RawInputModifiers.LeftMouseButton);
        window.MouseUp(new Point(52, 104), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, clicks());
        Assert.Equal(0, scroll.Offset.Y);
        window.Close();
    }

    [AvaloniaFact]
    public void A_line_dragged_at_once_changes_places_and_the_list_does_not_scroll()
    {
        var list = new StackPanel();
        var names = new[] { "one", "two", "three" };
        foreach (var n in names) list.Children.Add(new Button { Content = n, Height = 40, Width = 200 });
        var saved = 0;
        HoldReorder.Attach(list, _ => "line", () => saved++, atOnce: true);
        var window = new Window { Width = 300, Height = 300, Content = list };
        DragScroll.Install(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.MouseDown(new Point(100, 20), MouseButton.Left);
        window.MouseMove(new Point(100, 60), RawInputModifiers.LeftMouseButton);
        window.MouseMove(new Point(100, 100), RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(new Point(100, 100), MouseButton.Left);
        Assert.Equal(new[] { "two", "three", "one" }, list.Children.Cast<Button>().Select(b => (string)b.Content!));
        Assert.Equal(1, saved);
        Assert.False(HoldReorder.Active);
        window.Close();
    }
}
