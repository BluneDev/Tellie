using Xunit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;
using Tellie.Playback;

namespace Tellie.Linux.Tests;

public class CaptionButtonTests
{
    [AvaloniaFact]
    public void The_very_corner_of_the_window_lights_the_close_button_and_presses_it()
    {
        var services = LinuxServices.Build();
        services.GetRequiredService<SettingsStore>().Update(s => s.LastLiveChannelId = null);
        Overlay.CloseAll();
        ThemeApplier.Apply(Application.Current!, services.GetRequiredService<SettingsStore>().Current); // the app does this as it starts
        var window = new MainWindow(services.GetRequiredService<ShellViewModel>(), services.GetRequiredService<PlayerService>(), services) { Width = 1280, Height = 720 };
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var close = (Button)window.FindControl<StackPanel>("CaptionButtons")!.Children[^1];
        var corner = new Point(window.ClientSize.Width - 0.5, 0.5);

        window.MouseMove(corner);
        Dispatcher.UIThread.RunJobs();

        Assert.True(close.IsPointerOver);
        var face = close.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First();
        Assert.True(window.TryFindResource("TvFocus", window.ActualThemeVariant, out var highlight));
        Assert.Equal(((ISolidColorBrush)highlight!).Color, ((ISolidColorBrush)face.Background!).Color);

        window.MouseDown(corner, MouseButton.Left);
        window.MouseUp(corner, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(closed);
    }
}
