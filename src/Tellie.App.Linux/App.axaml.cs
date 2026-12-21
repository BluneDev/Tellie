using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;

namespace Tellie.App.Linux;

public partial class App : Application
{
    public static IServiceProvider? Services { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Services == null)
        {
            Directory.CreateDirectory(AppPaths.Root);
            Log.Logger = new LoggerConfiguration().MinimumLevel.Information()
                .WriteTo.File(Path.Combine(AppPaths.LogDir, "tellie-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14, shared: true).CreateLogger();
            var backend = new AvaloniaUiBackend();
            Ui.Backend = backend; Dialogs.Host = backend;
            Services = LinuxServices.Build();
            ChannelLogos.Services = Services;
            var settings = Services.GetRequiredService<SettingsStore>();
            ThemeApplier.Apply(this, settings.Current);
            settings.Changed += s => Ui.Post(() => ThemeApplier.Apply(this, s));
            desktop.MainWindow = new MainWindow(Services.GetRequiredService<ShellViewModel>(), Services.GetRequiredService<Tellie.Playback.PlayerService>());
            desktop.Exit += (_, _) => { try { (Services as IDisposable)?.Dispose(); } catch { } Log.CloseAndFlush(); };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
