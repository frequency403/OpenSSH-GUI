using System.Reflection;
using Avalonia;
using Avalonia.Media;
using JetBrains.Annotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenSSH_GUI.Core;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.OpenSsh;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.SshConfig.Extensions;
using ReactiveUI.Avalonia;
using Serilog;
using Serilog.Core;
using Serilog.Sinks.SystemConsole.Themes;
using LoggerConfiguration = Serilog.LoggerConfiguration;

namespace OpenSSH_GUI;

[UsedImplicitly]
internal sealed class Program
{
    private const SshConfigFiles ConfigFile = SshConfigFiles.Config;
    public const string AppName = "OpenSSH GUI";
    public const string VersionEnvVar = "RUNNING_VERSION";

    private static string GetHostVersion(Assembly? assembly) => assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                                                                    ?.InformationalVersion
                                                                ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
                                                                ?? "0.0.0";

    private static void ConfigureOpenSshGuiLogger(
        ApplicationConfiguration bootstrapConfig,
        LoggingLevelSwitch levelSwitch,
        LoggerConfiguration loggerConfiguration)
    {
        var loggerConfig = bootstrapConfig.LoggerConfiguration;
        Directory.CreateIfNotExists(loggerConfig.LogFilePath);

        loggerConfiguration
            .Enrich.FromLogContext()
            .MinimumLevel.ControlledBy(levelSwitch)
#if DEBUG
            .WriteTo.Console(
                outputTemplate: loggerConfig.LogOutputTemplate,
                theme: AnsiConsoleTheme.Code)
#endif
            .WriteTo.File(
                loggerConfig.LogFileFullPath,
                outputTemplate: loggerConfig.LogOutputTemplate,
                rollingInterval: RollingInterval.Day);
    }

#pragma warning disable CA1416
    [STAThread]
    public static int Main(string[] args)
    {
        // OpenSSH starts the application to ask for a passphrase or a PIN. This process has no window.
        if (AskPass.RunIfRequested(args) is { } exitCode) return exitCode;

        using var mainCancellationTokenSource = new CancellationTokenSource();

        var bootstrapConfig = ApplicationConfiguration.LoadOrRepair(ApplicationConfiguration.DefaultApplicationConfigurationFileFullPath);
        var levelSwitch = new LoggingLevelSwitch(bootstrapConfig.LogLevel);

        using var host = new HostBuilder() // without appsettings.json from the working directory and without environment variables
            .AddMutableConfiguration(ApplicationConfiguration.DefaultApplicationConfigurationFileFullPath, SourceGenerationContext.Default.ApplicationConfiguration, false)
            .ConfigureAppConfiguration(ConfigureAppConfiguration)
            .ConfigureServices(services => services.AddSingleton(levelSwitch))
            .RegisterOpenSshGuiServices()
            .UseSerilog((_, _, loggerConfig) =>
                ConfigureOpenSshGuiLogger(bootstrapConfig, levelSwitch, loggerConfig))
            .Build();

        var appBuilder = AppBuilder.Configure(() => host.Services.GetRequiredService<App>())
            .UseSkia()
            .UsePlatformDetect()
            // Uses X11 when there is no Wayland compositor. Has no effect on Windows and macOS.
            .UseWaylandWithFallback()
            // Wayland has no window icons: the desktop finds the icon through the .desktop file with this name.
            .With(new WaylandPlatformOptions { AppId = Assembly.GetExecutingAssembly().GetMetadata("ApplicationId") })
            .WithInterFont()
            // The start must not depend on fonts of the operating system.
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            .UseReactiveUI(configure =>
            {
                configure
                    .WithPlatformServices()
                    .WithAvalonia()
                    .WithExceptionHandler(host.Services.GetRequiredService<ExceptionHandler>());
            });

        host.Start();
        appBuilder.StartWithClassicDesktopLifetime(args);
        host.StopAsync(mainCancellationTokenSource.Token).GetAwaiter().GetResult();
        return 0;
    }
#pragma warning restore CA1416

    private static void ConfigureAppConfiguration(HostBuilderContext hostBuilderContext,
        IConfigurationBuilder configurationBuilder)
    {
        var path = ConfigFile.GetPathOfFile();
        configurationBuilder.AddSshConfig(
            source =>
            {
                source.Path = path;
                source.Optional = true;
                source.ReloadOnChange = true;
                source.ResolveFileProvider();
                // The file belongs to ssh. An entry that this application does not understand must not stop it.
                source.OnLoadException = context =>
                {
                    LoggingAction(path, context.Exception);
                    context.Ignore = true;
                };
            }, LoggingAction);

        configurationBuilder.AddInMemoryCollection(
        [
            new KeyValuePair<string, string?>(VersionEnvVar, GetHostVersion(Assembly.GetEntryAssembly()))
        ]);
    }

    private static void LoggingAction(string arg1, Exception arg2) { Log.Logger.Error(arg2, "Failed to load SSH config file: {Path}", arg1); }
}
