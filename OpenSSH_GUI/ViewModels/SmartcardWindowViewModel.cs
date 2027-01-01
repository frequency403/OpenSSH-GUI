using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using JetBrains.Annotations;
using Material.Icons;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>A key on a smart card or token.</summary>
/// <param name="Key">The public key.</param>
/// <param name="IsInAgent">Whether the SSH agent can use it.</param>
public sealed record SmartcardKey(AuthorizedKey Key, bool IsInAgent)
{
    /// <summary>The name of the key on the card, or its fingerprint if it has none.</summary>
    public string Name => Key.Comment is { Length: > 0 } comment ? comment : Key.Fingerprint;

    /// <summary>The text that screen readers say for the entry.</summary>
    public override string ToString() => Name;
}

/// <summary>Shows the keys of the connected smart cards and tokens and makes them available through the SSH agent.</summary>
[UsedImplicitly]
public sealed partial class SmartcardWindowViewModel(
    ILogger<SmartcardWindowViewModel> logger,
    ISmartcardService smartcardService,
    ISshAgentService agentService,
    IMessageBoxProvider messageBoxProvider,
    IMutableConfiguration<ApplicationConfiguration> configuration,
    ActivityLog activities) : ViewModelBase
{
    [Reactive] private IReadOnlyList<string> _drivers = [];
    [Reactive] private string? _selectedDriver;

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<SmartcardKey> _keys = [];

    /// <summary>What is missing, if there is no key to show.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _emptyText;

    /// <summary>Whether the cards are read or the SSH agent changes. Both can take several seconds.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isBusy;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasKeysInAgent;

    /// <inheritdoc />
    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        var drivers = smartcardService.FindDrivers();
        var chosen = configuration.Current.SmartcardDriver;
        if (File.Exists(chosen) && !drivers.Contains(chosen)) drivers = [chosen, ..drivers];
        Drivers = drivers;
        SelectedDriver = drivers.Contains(chosen) ? chosen : drivers.FirstOrDefault();
        await base.InitializeAsync(cancellationToken);

        // The window opens before the cards are read, because a driver can need several seconds for it.
        this.WhenAnyValue(viewModel => viewModel.SelectedDriver).Subscribe(_ => RefreshCommand.Execute().Subscribe()).DisposeWith(Disposables);
        // The PIN must not go to the card of another driver the next time.
        this.WhenAnyValue(viewModel => viewModel.SelectedDriver).Skip(1).OfType<string>()
            .Subscribe(driver => RememberDriverCommand.Execute(driver).Subscribe()).DisposeWith(Disposables);
    }

    [ReactiveCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        // Another driver can be selected while the cards are read.
        string? driver;
        do
        {
            driver = SelectedDriver;
            Keys = [];
            HasKeysInAgent = false;
            EmptyText = driver is null ? StringsAndTexts.SmartcardWindowNoDriver : StringsAndTexts.SmartcardWindowReading;
            if (driver is null) return;
            await RunAsync(() => ReadAsync(driver, cancellationToken));
        } while (driver != SelectedDriver);
    }

    private async Task ReadAsync(string driver, CancellationToken cancellationToken)
    {
        try
        {
            var keys = await smartcardService.GetKeysAsync(driver, cancellationToken);
            var loaded = await GetLoadedKeysAsync(cancellationToken);
            Keys = [..keys.Select(key => new SmartcardKey(key, loaded.Contains(key.Fingerprint)))];
            HasKeysInAgent = Keys.Any(key => key.IsInAgent);
            EmptyText = Keys.Count == 0 ? StringsAndTexts.SmartcardWindowEmpty : null;
        }
        catch (KeyOperationException e)
        {
            logger.LogWarning(e, "The smart cards could not be read");
            EmptyText = e.KeyErrorText;
        }
    }

    private async Task<HashSet<string>> GetLoadedKeysAsync(CancellationToken cancellationToken)
    {
        try
        {
            return [..(await agentService.GetIdentitiesAsync(cancellationToken)).Select(identity => identity.Fingerprint)];
        }
        catch (SshAgentUnavailableException e)
        {
            logger.LogDebug(e, "No SSH agent available");
            return [];
        }
    }

    [ReactiveCommand]
    private async Task ChooseDriverAsync()
    {
        if (GetTopLevel() is not { StorageProvider: { } storageProvider }) return;
        var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = StringsAndTexts.SmartcardWindowChooseDriver });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) UseDriver(path);
    }

    /// <summary>Adds the library to the list and selects it.</summary>
    public void UseDriver(string path)
    {
        if (!Drivers.Contains(path)) Drivers = [path, ..Drivers];
        SelectedDriver = path;
    }

    [ReactiveCommand]
    private Task RememberDriverAsync(string driver, CancellationToken cancellationToken = default) =>
        configuration.ExecuteConfigurationUpdateAsync(settings => settings.SmartcardDriver = driver, cancellationToken);

    [ReactiveCommand]
    private async Task CopyPublicKeyAsync(SmartcardKey key)
    {
        if (GetTopLevel() is not { Clipboard: { } clipboard }) return;
        await clipboard.SetTextAsync(key.Key.Line);
        await clipboard.FlushAsync();
        activities.AddSuccess(string.Format(StringsAndTexts.ActivityPublicKeyCopied, key.Name));
    }

    [ReactiveCommand]
    private async Task AddToAgentAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedDriver is not { } driver) return;
        using var pin = await messageBoxProvider.ShowSecureInputAsync(
            new SecureInputParams { Title = StringsAndTexts.SmartcardPinTitle, Prompt = StringsAndTexts.SmartcardPinPrompt });
        if (pin is not { Value.Length: > 0 }) return;
        await ChangeAgentAsync(() => smartcardService.AddToAgentAsync(driver, pin.Value, cancellationToken), StringsAndTexts.ActivitySmartcardAdded, cancellationToken);
    }

    [ReactiveCommand]
    private Task RemoveFromAgentAsync(CancellationToken cancellationToken = default) => SelectedDriver is { } driver
        ? ChangeAgentAsync(() => smartcardService.RemoveFromAgentAsync(driver, cancellationToken), StringsAndTexts.ActivitySmartcardRemoved, cancellationToken)
        : Task.CompletedTask;

    private async Task ChangeAgentAsync(Func<Task> change, string successText, CancellationToken cancellationToken)
    {
        try
        {
            await RunAsync(change);
            activities.AddSuccess(successText);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The SSH agent did not accept the change");
            var text = e is SshAgentUnavailableException ? StringsAndTexts.SshAgentWindowUnavailable : e.KeyErrorText;
            activities.AddFailure(text);
            await messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.Error, text, MessageBoxButtons.Ok, MaterialIconKind.ErrorOutline);
        }

        await RefreshAsync(cancellationToken);
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        try
        {
            await action();
        }
        finally
        {
            IsBusy = false;
        }
    }
}
