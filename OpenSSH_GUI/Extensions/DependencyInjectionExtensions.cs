using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenSSH_GUI.Core;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Core.Services.Hosted;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Services;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;

namespace OpenSSH_GUI.Extensions;

public static class DependencyInjectionExtensions
{
    extension(IHostBuilder builder)
    {
        internal IHostBuilder RegisterOpenSshGuiServices()
        {
            builder.ConfigureServices((_, services) =>
            {
                services.AddSingleton<App>();
                services.AddSingleton<Application>(sp => sp.GetRequiredService<App>());
                services.AddSingleton<ExceptionHandler>();
                services.PostConfigure<ApplicationConfiguration>(configuration =>
                {
                    // The file can be edited by hand while the application is running.
                    configuration.LookupPaths ??= ApplicationConfiguration.Default.LookupPaths;
                    configuration.LoggerConfiguration ??= ApplicationConfiguration.Default.LoggerConfiguration;
                    if (configuration.FontSize is < ApplicationConfiguration.MinimumFontSize or > ApplicationConfiguration.MaximumFontSize)
                        configuration.FontSize = ApplicationConfiguration.Default.FontSize;
                });
                services.AddSingleton<IKnownHostKeyStore, KnownHostKeyStore>();
                services.AddSingleton<IServerKeyStore, ServerKeyStore>();
                services.AddSingleton<IHostKeyTrustPrompt, HostKeyTrustPrompt>();
                services.AddSingleton<IErrorReportPrompt, ErrorReportPrompt>();
                services.AddSingleton<ServerConnectionService>();
                services.AddSingleton<SshConfigHosts>();
                services.AddSingleton<ActivityLog>();
                services.AddSingleton<DirectoryCrawler>();
                services.AddSingleton<IDirectoryCrawler>(sp => sp.GetRequiredService<DirectoryCrawler>());
                services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
                services.AddSingleton<IKeyFileBackupService, KeyFileBackupService>();
                services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
                services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
                services.AddSingleton<IFileOwnershipService, FileOwnershipService>();
                services.AddSingleton<SshKeyManager>();
                services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
                services.AddSingleton<ISudoPasswordPrompt, SudoPasswordPrompt>();
                services.AddSingleton<ISshdConfigService, SshdConfigService>();
                services.AddSingleton<ISshBackupService, SshBackupService>();
                services.AddSingleton<ISshAgentService, SshAgentService>();
                services.AddSingleton<ISecurityKeyPrompt, SecurityKeyPrompt>();
                services.AddSingleton<ISecurityKeyService, SecurityKeyService>();
                services.AddSingleton<ISmartcardService, SmartcardService>();
                services.AddSingleton<IGitConfigService, GitConfigService>();
                services.AddSingleton<IHealthCheckService, HealthCheckService>();

                services.AddSingleton<Window>(sp => sp.GetRequiredKeyedService<MainWindow>(nameof(MainWindow)));
                services.AddTransient<IDialogHost>(sp => sp.GetRequiredKeyedService<MainWindow>(nameof(MainWindow)));

                services.RegisterViewWithViewModel<MainWindow, MainWindowViewModel>(ServiceLifetime.Singleton);
                services.RegisterViewWithViewModel<ExportWindow, ExportWindowViewModel>();
                services.RegisterViewWithViewModel<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
                services.RegisterViewWithViewModel<EditSshConfigWindow, EditSshConfigViewModel>();
                services.RegisterViewWithViewModel<EditSshdConfigWindow, EditSshdConfigViewModel>();
                services.RegisterViewWithViewModel<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>();
                services.RegisterViewWithViewModel<ConnectToServerWindow, ConnectToServerViewModel>();
                services.RegisterViewWithViewModel<AddKeyWindow, AddKeyWindowViewModel>();
                services.RegisterViewWithViewModel<ApplicationSettingsWindow, ApplicationSettingsViewModel>();
                services.RegisterViewWithViewModel<FileInfoWindow, FileInfoWindowViewModel>();
                services.RegisterViewWithViewModel<RestoreBackupWindow, RestoreBackupWindowViewModel>();
                services.RegisterViewWithViewModel<SshAgentWindow, SshAgentWindowViewModel>();
                services.RegisterViewWithViewModel<KeyMapWindow, KeyMapViewModel>();
                services.RegisterViewWithViewModel<KeyRotationWindow, KeyRotationViewModel>();
                services.RegisterViewWithViewModel<SmartcardWindow, SmartcardWindowViewModel>();
                services.RegisterViewWithViewModel<HealthCheckWindow, HealthCheckWindowViewModel>();

                services.AddTransient<IMessageBoxProvider, MessageBoxProvider>();
                services.AddTransient<KeyActions>();
                services.AddTransient<SshKeyFile>();
                services.AddHostedService<FileSystemAnalyzer>();
            });
            return builder;
        }
    }
}