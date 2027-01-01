using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using JetBrains.Annotations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using Renci.SshNet;
using Serilog.Core;

namespace OpenSSH_GUI;

internal class DoubleToleranceComparer(double epsilon) : IEqualityComparer<double>
{
    public bool Equals(double x, double y) => Math.Abs(x - y) < epsilon;

    public int GetHashCode(double obj) => 0;
}

[UsedImplicitly]
public class App(
    ILogger<App> logger,
    IServiceProvider serviceProvider,
    IHostApplicationLifetime hostApplicationLifetime) : Application
{
    internal const string SystemFontSize = "SystemFontSize";
    private const string MaterialIconSize = "MaterialIconSize";
    private const string HintFontSize = "HintFontSize";
    private static readonly MultipleDisposable Disposables = new();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

#if DEBUG
        this.AttachDeveloperTools();
#endif
    }

    public override async void OnFrameworkInitializationCompleted()
    {
        try
        {
            base.OnFrameworkInitializationCompleted();
            SshNetLoggingConfiguration.InitializeLogging(serviceProvider.GetRequiredService<ILoggerFactory>());
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                serviceProvider.GetRequiredService<ExceptionHandler>().OnNext(args.Exception);
                args.Handled = true;
            };

            try
            {
                ApplyConfiguration();
                if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
                // SIGTERM and Ctrl+C only stop the host, not the user interface.
                hostApplicationLifetime.ApplicationStopping.Register(() => Dispatcher.UIThread.Post(() => desktop.Shutdown()));
                // X11 window managers can refuse the focus to a dialog, because its owner is already disabled (https://github.com/AvaloniaUI/Avalonia/issues/23212).
                // The first key would then only move the focus. The event comes before the window is shown, so this waits for Opened.
                Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => window.Opened += (_, _) => window.Activate());
                desktop.MainWindow = await serviceProvider.ResolveViewAsync<MainWindow, MainWindowViewModel>();

                if (Current is not null)
                {
                    Current.Resources
                        .GetResourceObservable(SystemFontSize)
                        .Select(fs => fs as double?)
                        .Where(fs => fs.HasValue)
                        .Select(fs => fs!.Value)
                        .DistinctUntilChanged(new DoubleToleranceComparer(0.1))
                        .Subscribe(FontSizeChanged)
                        .DisposeWith(Disposables);
                }

                logger.LogInformation("MainWindow created");
                desktop.MainWindow.Opened += OnMainWindowOpened;
            }
            catch (Exception e)
            {
                logger.LogError(e, "Error during application initialization");
            }
        }
        catch (Exception e)
        {
            logger.LogError(e, "Unhandled error during application initialization");
        }
    }

    /// <summary>Opens the same page as "About" in the help menu of the main window.</summary>
    private void OnAboutClick(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow { ViewModel: { } viewModel } })
            ((ICommand)viewModel.OpenBrowserCommand).Execute(2);
    }

    private void ApplyConfiguration()
    {
        var configuration = serviceProvider.GetRequiredService<IMutableConfiguration<ApplicationConfiguration>>().Current;
        Resources[SystemFontSize] = configuration.FontSize;
        RequestedThemeVariant = configuration.PreferredTheme switch
        {
            ThemeVariant.Light => Avalonia.Styling.ThemeVariant.Light,
            ThemeVariant.Dark => Avalonia.Styling.ThemeVariant.Dark,
            _ => Avalonia.Styling.ThemeVariant.Default
        };

        var levelSwitch = serviceProvider.GetRequiredService<LoggingLevelSwitch>();
        levelSwitch.MinimumLevel = configuration.LogLevel;
    }

    private static void FontSizeChanged(double fontSize)
    {
        if (Current is null) return;
        var materialIconSize = fontSize + 4;
        Current.Resources[MaterialIconSize] = materialIconSize;
        Current.Resources[HintFontSize] = Math.Max(ApplicationConfiguration.MinimumFontSize, fontSize - 2);
        // The theme uses these sizes for menus, buttons, input fields and tooltips.
        Current.Resources["ControlContentThemeFontSize"] = fontSize;
        Current.Resources["ToolTipContentThemeFontSize"] = fontSize;
    }

    /// <summary>
    ///     Triggers the initial SSH key search after the main window has been presented,
    ///     ensuring the UI is fully ready before background work begins.
    /// </summary>
    private async void OnMainWindowOpened(object? sender, EventArgs e)
    {
        try
        {
            if (sender is Window window)
            {
                window.Opened -= OnMainWindowOpened;
                window.Topmost = true;
                logger.LogDebug("Trying to bring {WindowName} to front", sender.GetType().Name ?? "null");
                window.Activate();

                Dispatcher.Post(
                    () =>
                    {
                        logger.LogDebug("Window is not set as topmost anymore");
                        window.Topmost = false;
                    }, DispatcherPriority.Background);
            }

            try
            {
                (await serviceProvider.GetRequiredKeyedService<MainWindow>(nameof(MainWindow)).ViewModel!.LoadKeysAsync(hostApplicationLifetime.ApplicationStopping)).ThrowIfFailure();
                logger.LogInformation("Initial key search completed");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Initial key search failed");
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Error handling MainWindowOpened event");
        }
    }
}