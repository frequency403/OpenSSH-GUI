using Avalonia.Controls;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Health;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Extensions;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Views;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;
using Renci.SshNet.Common;

namespace OpenSSH_GUI.ViewModels;

/// <summary>
///     Replaces a key on all servers that are known to have it: adds the new key, tests the login with it, and removes the old one
///     after a confirmation. The servers themselves hold the progress, so the replacement can be continued at any time.
/// </summary>
[UsedImplicitly]
public sealed partial class KeyRotationViewModel : ViewModelBase<SshKeyFile>
{
    private readonly ActivityLog _activities;
    private readonly IMutableConfiguration<ApplicationConfiguration> _configuration;
    private readonly IDialogHost _dialogHost;
    private readonly IHealthCheckService _healthCheck;
    private readonly SshConfigHosts _hosts;
    private readonly KeyActions _keyActions;
    private readonly SshKeyManager _keyManager;
    private readonly ILogger<KeyRotationViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private readonly ServerConnectionService _serverConnectionService;
    private readonly IServerKeyStore _serverKeyStore;
    private readonly IServiceProvider _serviceProvider;

    private CancellationTokenSource? _cancellation;
    private Task _running = Task.CompletedTask;

    /// <summary>The key to replace.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private SshKeyFile? _oldKey;

    /// <summary>The key that replaces it.</summary>
    [Reactive] private SshKeyFile? _newKey;

    /// <summary>The other keys of this computer.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<SshKeyFile> _availableKeys = [];

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<KeyRotationServer> _servers = [];

    /// <summary>Git hosts have no <c>authorized_keys</c>, so the user has to change the keys on their website.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<KeyRotationServer> _gitHosts = [];

    /// <summary>The lines of the SSH config that use the old key.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<KeyRotationConfigLine> _configLines = [];

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isBusy;

    /// <summary>Whether a login with both keys can be tested.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canCheck;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canDistribute;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canRemove;

    /// <summary>Whether every known server is done and the new key can take over the file name of the old one.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canTakeOverName;

    /// <summary>How many servers are done.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private string _summary = string.Empty;

    private bool _tookOverName;

    public KeyRotationViewModel(
        ILogger<KeyRotationViewModel> logger, ServerConnectionService serverConnectionService, IServerKeyStore serverKeyStore, SshKeyManager keyManager,
        SshConfigHosts hosts, IHealthCheckService healthCheck, IMutableConfiguration<ApplicationConfiguration> configuration, IMessageBoxProvider messageBoxProvider,
        IDialogHost dialogHost, IServiceProvider serviceProvider, KeyActions keyActions, ActivityLog activities)
    {
        _logger = logger;
        _serverConnectionService = serverConnectionService;
        _serverKeyStore = serverKeyStore;
        _keyManager = keyManager;
        _hosts = hosts;
        _healthCheck = healthCheck;
        _configuration = configuration;
        _messageBoxProvider = messageBoxProvider;
        _dialogHost = dialogHost;
        _serviceProvider = serviceProvider;
        _keyActions = keyActions;
        _activities = activities;

        this.WhenAnyValue(vm => vm.NewKey).Subscribe(key =>
        {
            // What was tested with another key says nothing about this one.
            foreach (var server in Servers.Concat(GitHosts).Where(server => server.State is not KeyRotationState.Replaced))
                server.Reset(key is not null && server.Record.Contains(key.Fingerprint));
            Update();
        }).DisposeWith(Disposables);
    }

    private IEnumerable<KeyRotationServer> ServersToDistribute =>
        Servers.Where(server => server is { IsSelected: true, State: KeyRotationState.Pending or KeyRotationState.Failed });

    private IEnumerable<KeyRotationServer> ServersToRemove => Servers.Where(server => server is { IsSelected: true, State: KeyRotationState.Verified });

    /// <inheritdoc />
    public override async ValueTask InitializeAsync(SshKeyFile? parameters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        OldKey = parameters;
        var hosts = _hosts.GetAll();
        GitHost[] gitHosts = [.._configuration.Current.GitHosts.Where(host => host is { IsValid: true })];
        var servers = (await _serverKeyStore.GetAllAsync(cancellationToken)).Where(record => record.Contains(OldKey.Fingerprint))
            .Select(record => new KeyRotationServer(
                record, hosts.FirstOrDefault(host => SshConfigHosts.IsAccount(host, record))?.Patterns[0],
                record.IsGitHost ? gitHosts.FirstOrDefault(host => host.IsAccount(record)) : null))
            .OrderBy(server => server.Title, StringComparer.OrdinalIgnoreCase)
            .ToLookup(server => server.Record.IsGitHost);
        Servers = [..servers[false]];
        GitHosts = [..servers[true]];
        foreach (var server in Servers) server.WhenAnyValue(row => row.IsSelected).Subscribe(_ => Update()).DisposeWith(Disposables);
        UpdateAvailableKeys();
        UpdateConfigLines();
        // An interrupted replacement continues with the same key.
        if (_configuration.Current.KeyReplacements?.GetValueOrDefault(OldKey.Fingerprint) is { } fingerprint)
            NewKey = AvailableKeys.FirstOrDefault(key => key.Fingerprint == fingerprint);
        Update();
        await base.InitializeAsync(parameters, cancellationToken);
    }

    /// <summary>Opens the window for a new key and selects the key that the user created there.</summary>
    [ReactiveCommand]
    private async Task CreateKeyAsync(CancellationToken cancellationToken = default)
    {
        var existing = _keyManager.SshKeys.ToHashSet();
        var window = await _serviceProvider.ResolveViewAsync<AddKeyWindow, AddKeyWindowViewModel>(token: cancellationToken);
        window.ViewModel!.SuggestReplacement(OldKey!);
        await _dialogHost.ShowDialog(window);
        UpdateAvailableKeys();
        if (AvailableKeys.FirstOrDefault(key => !existing.Contains(key)) is { } created) NewKey = created;
    }

    /// <summary>Adds the new key to the selected servers and tests the login with it. The old key stays.</summary>
    [ReactiveCommand]
    private Task DistributeAsync() => RunAsync(async token =>
    {
        KeyRotationServer[] servers = [..ServersToDistribute];
        if (servers.Length == 0) return;
        // Saved first, so that the health check finds a replacement that was interrupted.
        await _configuration.ExecuteConfigurationUpdateAsync(settings => (settings.KeyReplacements ??= [])[OldKey!.Fingerprint] = NewKey!.Fingerprint);
        foreach (var server in servers)
        {
            token.ThrowIfCancellationRequested();
            await RunStepAsync(server, string.Format(StringsAndTexts.ActivityRotationAdding, NewKey!.FileName, server.Title), StringsAndTexts.KeyRotationWindowAddFailed, () => AddNewKeyAsync(server, token), token);
        }
    });

    private async Task<(KeyRotationState, string)> AddNewKeyAsync(KeyRotationServer server, CancellationToken token)
    {
        var result = await _serverConnectionService.AddReplacementKeyAsync(CreateLogin(server.Record, OldKey!, NewKey!), OldKey!, NewKey!, token);
        return result switch
        {
            { OldKeyFound: false, LoginWorks: true } => (KeyRotationState.Failed, StringsAndTexts.KeyRotationWindowStillAccepted),
            { OldKeyFound: false } => (KeyRotationState.Replaced, StringsAndTexts.KeyRotationWindowOldKeyMissing),
            { LoginWorks: true } => (KeyRotationState.Verified, StringsAndTexts.KeyRotationWindowVerified),
            _ => (KeyRotationState.Failed, string.Format(StringsAndTexts.KeyRotationWindowAddFailed, GetLoginError(result.ServerOs)))
        };
    }

    private string GetLoginError(PlatformID serverOs) => serverOs switch
    {
        _ when NewKey!.IsSecurityKey => StringsAndTexts.MainWindowUploadKeyLoginFailedSecurityKey,
        PlatformID.Win32NT => StringsAndTexts.MainWindowUploadKeyLoginFailedWindows,
        _ => StringsAndTexts.MainWindowUploadKeyLoginFailed
    };

    /// <summary>Removes the old key from the selected servers on which the login with the new key works, after a confirmation.</summary>
    [ReactiveCommand]
    private async Task RemoveOldKeyAsync(CancellationToken cancellationToken = default)
    {
        KeyRotationServer[] servers = [..ServersToRemove];
        if (servers.Length == 0 || IsBusy) return;
        var question = string.Format(StringsAndTexts.KeyRotationWindowRemoveQuestion, OldKey!.FileName, JoinNames(servers));
        if (Servers.Where(server => server.State is not KeyRotationState.Replaced).Except(servers).ToArray() is { Length: > 0 } others)
            question = $"{question}\n\n{string.Format(StringsAndTexts.KeyRotationWindowRemoveOthers, JoinNames(others))}";
        if (ConfigLines.Count > 0) question = $"{question}\n\n{StringsAndTexts.KeyRotationWindowRemoveConfig}";
        if (!await _messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.KeyRotationWindowRemove, question)) return;
        await RunAsync(async token =>
        {
            foreach (var server in servers)
            {
                token.ThrowIfCancellationRequested();
                await RunStepAsync(server, string.Format(StringsAndTexts.ActivityRotationRemoving, OldKey.FileName, server.Title), StringsAndTexts.KeyRotationWindowRemoveFailed, async () =>
                    await _serverConnectionService.RemoveReplacedKeyAsync(CreateLogin(server.Record, NewKey!), OldKey, NewKey!, token) switch
                    {
                        KeyRemoval.Removed => (KeyRotationState.Replaced, StringsAndTexts.KeyRotationWindowReplaced),
                        KeyRemoval.StillAccepted => (KeyRotationState.Failed, StringsAndTexts.KeyRotationWindowStillAccepted),
                        _ => (KeyRotationState.Failed, StringsAndTexts.KeyRotationWindowRestored)
                    }, token);
            }
        });

        static string JoinNames(IEnumerable<KeyRotationServer> servers) => string.Join(Environment.NewLine, servers.Select(server => $"•  {server.Title} ({server.Address})"));
    }

    /// <summary>Copies the new public key and opens the page of the Git host.</summary>
    [ReactiveCommand]
    private async Task OpenKeyPageAsync(KeyRotationServer server)
    {
        if (server.GitHost is { } host && NewKey is { } key) await _keyActions.OpenGitKeyPageAsync(new GitHostKey(host, key), GetTopLevel() as TopLevel);
    }

    /// <summary>Tests which of both keys the Git host accepts.</summary>
    [ReactiveCommand]
    private Task CheckGitHostAsync(KeyRotationServer server) => RunAsync(token => RunStepAsync(
        server, string.Format(StringsAndTexts.ActivityGitTestingLogin, server.Title), "{0}", async () =>
        {
            if (await TryLoginAsync(NewKey!) is not { } answer) return (KeyRotationState.Failed, string.Format(StringsAndTexts.KeyRotationWindowGitAdd, NewKey!.FileName));
            if (await TryLoginAsync(OldKey!) is null) return (KeyRotationState.Replaced, StringsAndTexts.KeyRotationWindowGitReplaced);
            return (KeyRotationState.Verified, $"{string.Format(StringsAndTexts.KeyRotationWindowGitRemove, OldKey!.FileName)}\n{answer}".TrimEnd());

            async Task<string?> TryLoginAsync(SshKeyFile key)
            {
                try
                {
                    return await _serverConnectionService.GetLoginMessageAsync(CreateLogin(server.Record, key), token);
                }
                catch (SshAuthenticationException e)
                {
                    _logger.LogInformation(e, "The Git host rejected the key");
                    return null;
                }
            }
        }, token));

    [ReactiveCommand]
    private void Cancel() => _cancellation?.Cancel();

    [ReactiveCommand]
    private async Task EditConfigAsync(KeyRotationConfigLine line, CancellationToken cancellationToken = default)
    {
        var editor = await _serviceProvider.ResolveViewAsync<EditSshConfigWindow, EditSshConfigViewModel>(token: cancellationToken);
        editor.SelectLine(line.Entry.Line);
        await _dialogHost.ShowDialog(editor);
        UpdateConfigLines();
        Update();
    }

    /// <summary>
    ///     Gives the new key the file name of the old one, because <c>ssh</c> and other programs look for it there. The old key gets
    ///     another name and is not deleted.
    /// </summary>
    [ReactiveCommand]
    private async Task TakeOverNameAsync(CancellationToken cancellationToken = default)
    {
        if (OldKey is not { AbsoluteFilePath: { } oldPath } oldKey || NewKey is not { FileName: { } newFileName } newKey) return;
        var title = StringsAndTexts.KeyRotationWindowTakeOverName;
        var name = Path.WithoutKeyExtension(Path.GetFileName(oldPath));
        var backupName = AddKeyWindowViewModel.FindFreeName(Path.GetDirectoryName(oldPath)!, $"{name}_old");
        if (!await _messageBoxProvider.ConfirmAsync(title, string.Format(StringsAndTexts.KeyRotationWindowTakeOverNameQuestion, newFileName, name, backupName))) return;
        try
        {
            (await _keyManager.RenameKeyAsync(oldKey, backupName, token: cancellationToken)).ThrowIfFailure();
            try
            {
                (await _keyManager.RenameKeyAsync(newKey, name, token: cancellationToken)).ThrowIfFailure();
            }
            catch
            {
                (await _keyManager.RenameKeyAsync(oldKey, name, token: CancellationToken.None)).ThrowIfFailure();
                throw;
            }

            _tookOverName = true;
            _activities.AddSuccess(string.Format(StringsAndTexts.ActivityKeyRenamed, newFileName, name));
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error taking over the file name");
            _activities.AddFailure(title, e.KeyErrorText);
            await _messageBoxProvider.ShowKeyErrorAsync(title, e);
        }

        UpdateConfigLines();
        Update();
    }

    /// <summary>Closing the window ends the replacement after the change that is being made on a server.</summary>
    public override async Task<bool> CanCloseAsync()
    {
        _cancellation?.Cancel();
        await _running;
        return true;
    }

    /// <summary>The login at a server with these keys. The jump hosts can be servers on which the old key was replaced before.</summary>
    private KeyConnectionCredentials CreateLogin(ServerKeyRecord server, params SshKeyFile[] keys) => new($"[{server.Host}]:{server.Port}", server.User, keys)
    {
        JumpHosts = server.IsGitHost ? [] : _hosts.GetJumpHosts(_hosts.Resolve(server), OldKey!, NewKey!)
    };

    private Task RunAsync(Func<CancellationToken, Task> operation)
    {
        return IsBusy || OldKey is null || NewKey is null ? Task.CompletedTask : _running = RunCoreAsync();

        async Task RunCoreAsync()
        {
            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            IsBusy = true;
            Update();
            try
            {
                await operation(cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                _logger.LogInformation("The user cancelled the replacement of a key");
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Error replacing a key");
                await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
            }
            finally
            {
                _cancellation = null;
                await ForgetFinishedReplacementAsync();
                IsBusy = false;
                Update();
            }
        }
    }

    /// <summary>Runs a step on one server. An error belongs to this server, the others continue.</summary>
    private async Task RunStepAsync(KeyRotationServer server, string activityText, string errorText, Func<Task<(KeyRotationState State, string Text)>> step, CancellationToken token)
    {
        using var activity = _activities.Start(activityText);
        server.Set(KeyRotationState.Running, activityText);
        try
        {
            var (state, text) = await step();
            server.Set(state, text);
            if (state is KeyRotationState.Failed) activity.Fail(text);
            else activity.Succeed($"{server.Title}: {text}");
        }
        catch (Exception e) when (token.IsCancellationRequested)
        {
            _logger.LogInformation(e, "A step of the replacement was cancelled");
            server.Set(KeyRotationState.Pending, StringsAndTexts.KeyRotationWindowCancelled);
            throw new OperationCanceledException(token);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "A step of the replacement failed");
            var text = string.Format(errorText, e.KeyErrorText);
            server.Set(KeyRotationState.Failed, text);
            activity.Fail(text);
        }
    }

    private async Task ForgetFinishedReplacementAsync()
    {
        try
        {
            if (_configuration.Current.KeyReplacements?.ContainsKey(OldKey!.Fingerprint) is not true) return;
            if ((await _serverKeyStore.GetAllAsync()).Any(record => record.Contains(OldKey!.Fingerprint))) return;
            await _configuration.ExecuteConfigurationUpdateAsync(settings => settings.KeyReplacements.Remove(OldKey!.Fingerprint));
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The finished replacement could not be removed from the settings");
        }
    }

    private void UpdateAvailableKeys()
    {
        var selected = NewKey;
        // The same key can be in several files.
        AvailableKeys = [.._keyManager.SshKeys.Where(key => key.Fingerprint != OldKey!.Fingerprint)];
        NewKey = selected;
    }

    private void UpdateConfigLines() => ConfigLines =
    [
        .._healthCheck.GetIdentityFiles().Where(line => Path.FileSystemComparer.Equals(line.Path, OldKey?.AbsoluteFilePath))
            .Select(line => new KeyRotationConfigLine(line))
    ];

    private void Update()
    {
        KeyRotationServer[] all = [..Servers, ..GitHosts];
        var replaced = all.Count(server => server.State is KeyRotationState.Replaced);
        CanCheck = !IsBusy && NewKey is { IsInitialized: true };
        CanDistribute = CanCheck && ServersToDistribute.Any();
        CanRemove = CanCheck && ServersToRemove.Any();
        CanTakeOverName = !IsBusy && !_tookOverName && all.Length > 0 && replaced == all.Length
                          && OldKey is { FileChangesAllowed: true } && NewKey is { FileChangesAllowed: true };
        Summary = all.Length == 0 ? string.Empty : string.Format(StringsAndTexts.KeyRotationWindowSummary, replaced, all.Length);
    }
}

/// <summary>A line of the SSH config that uses the old key.</summary>
public sealed record KeyRotationConfigLine(IdentityFileLine Entry)
{
    public string Text => string.Format(StringsAndTexts.KeyRotationWindowConfigLine, Path.GetFileName(Entry.ConfigFile), Entry.Line, Entry.Value);

    /// <summary>Whether the editor of the application can open the file.</summary>
    public bool CanEdit => Entry.ConfigFile == SshConfigFiles.Config.GetPathOfFile();

    public string ToolTip => CanEdit ? StringsAndTexts.HealthCheckMissingIdentityFileFix : StringsAndTexts.HealthCheckIncludedFile;
}
