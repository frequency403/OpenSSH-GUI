using Avalonia;
using Avalonia.Controls;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;
using ReactiveUI.Validation.Abstractions;
using ReactiveUI.Validation.Contexts;
using ReactiveUI.Validation.Extensions;
using SshNet.Keygen;
using SshNet.Keygen.SshKeyEncryption;

namespace OpenSSH_GUI.ViewModels;

[UsedImplicitly]
public sealed partial class AddKeyWindowViewModel : ViewModelBase, IValidatableViewModel
{
    private const string KeyPrefix = "id";

    /// <summary>The library suggests RSA with 2048 bits.</summary>
    private const SshKeyType DefaultKeyType = SshKeyType.ED25519;

    private const int DefaultRsaKeySize = 4096;

    /// <summary>The end of the names that <c>ssh-keygen</c> suggests for security keys.</summary>
    private const string SecurityKeySuffix = "_sk";

    private static readonly SshKeyType[] SecurityKeyTypes = [SshKeyType.ECDSA, SshKeyType.ED25519];
    private readonly ActivityLog _activities;
    private readonly IOptionsMonitor<ApplicationConfiguration> _applicationConfigurationMonitor;
    private readonly ILogger<AddKeyWindowViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private readonly ISecurityKeyService _securityKeyService;
    private readonly SshKeyManager _sshKeyManager;

    [Reactive] private ApplicationConfiguration _applicationConfiguration = ApplicationConfiguration.Default;

    [ObservableAsProperty]
    public partial int[] AvailableKeySizes { get; }

    [ObservableAsProperty]
    public partial bool CanChangeKeySize { get; }

    [Reactive] private string _chosenPath = string.Empty;

    [ObservableAsProperty]
    public partial double ComboBoxFontSize { get; }

    [Reactive] private string _comment = SshKeyGenerateInfo.DefaultSshKeyComment;

    [Reactive] private SshKeyFormat _keyFormat = SshKeyGenerateInfo.DefaultSshKeyFormat;

    [Reactive] private string _keyName = string.Empty;

    [Reactive] private string _password = string.Empty;

    [Reactive] private string _repeatedPassword = string.Empty;

    [Reactive] private int _selectedKeySize;

    [Reactive] private SshKeyType _selectedKeyType = DefaultKeyType;

    /// <summary>Whether the private key is created on a security key (FIDO2).</summary>
    [Reactive] private bool _useSecurityKey;

    /// <summary>Whether the device stores the key so that other computers can load it.</summary>
    [Reactive] private bool _isResident;

    /// <summary>Whether every login with the security key needs its PIN.</summary>
    [Reactive] private bool _requiresPin;

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<SshKeyType> _availableKeyTypes = SshKeyTypes;

    /// <summary>Whether the application waits for the user to touch the security key.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isWaitingForSecurityKey;

    [ObservableAsProperty]
    public partial bool CanSubmit { get; }

    private CancellationTokenSource? _creating;

    public AddKeyWindowViewModel(ILogger<AddKeyWindowViewModel> logger,
        SshKeyManager sshKeyManager,
        IOptionsMonitor<ApplicationConfiguration> applicationConfigurationMonitor,
        Application application,
        IMessageBoxProvider messageBoxProvider,
        ISecurityKeyService securityKeyService,
        ActivityLog activities)
    {
        _securityKeyService = securityKeyService;
        _activities = activities;
        _logger = logger;
        _sshKeyManager = sshKeyManager;
        _applicationConfigurationMonitor = applicationConfigurationMonitor;
        _messageBoxProvider = messageBoxProvider;
        var comboBoxFontSize = (application.Resources[App.SystemFontSize] as double? ?? ApplicationConfiguration.Default.FontSize) - 2;
        _applicationConfiguration = _applicationConfigurationMonitor.CurrentValue;
        _applicationConfigurationMonitor.OnChange(conf =>
        {
            ApplicationConfiguration = conf;
        })?.DisposeWith(Disposables);

        // Posted, so the drop-down has its new items first. It clears the path when its selected item disappears.
        this.WhenAnyValue(vm => vm.ApplicationConfiguration)
            .ObserveOn(AvaloniaScheduler.Instance)
            .StartWith(ApplicationConfiguration)
            .Subscribe(config =>
            {
                ChosenPath = config.LookupPaths.FirstOrDefault() ?? SshConfigFilesExtension.GetBaseSshPath();
            }).DisposeWith(Disposables);

        _comboBoxFontSizeHelper = application.GetResourceObservable(App.SystemFontSize)
            .StartWith(application.Resources[App.SystemFontSize])
            .OfType<double>()
            .Select(e => e - 2)
            .ToProperty(this, vm => vm.ComboBoxFontSize, comboBoxFontSize)
            .DisposeWith(Disposables);

        var selectedKeyTypeChanged = this.WhenAnyValue(vm => vm.SelectedKeyType)
            .ObserveOnUiThread();

        _availableKeySizesHelper = selectedKeyTypeChanged
            .Select(e => e.SupportedKeySizes.OrderDescending().ToArray())
            .ToProperty(
                this, vm => vm.AvailableKeySizes,
                DefaultKeyType.SupportedKeySizes.OrderDescending().ToArray())
            .DisposeWith(Disposables);

        selectedKeyTypeChanged
            .Subscribe(e =>
            {
                UpdateDefaultKeyName();
                SelectedKeySize = e switch
                {
                    SshKeyType.ECDSA => SshKeyGenerateInfo.DefaultEcdsaSshKeyLength,
                    SshKeyType.ED25519 => SshKeyGenerateInfo.DefaultEd25519SshKeyLength,
                    SshKeyType.RSA => DefaultRsaKeySize,
                    _ => e.SupportedKeySizes.Max()
                };
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(vm => vm.UseSecurityKey)
            .ObserveOnUiThread()
            .Subscribe(useSecurityKey =>
            {
                // The selection changes first, because the drop-down clears it when its item disappears.
                if (useSecurityKey && !SecurityKeyTypes.Contains(SelectedKeyType)) SelectedKeyType = DefaultKeyType;
                AvailableKeyTypes = useSecurityKey ? SecurityKeyTypes : SshKeyTypes;
                if (useSecurityKey)
                {
                    KeyFormat = SshKeyFormat.OpenSSH;
                    // The only size that devices support.
                    SelectedKeySize = SshKeyGenerateInfo.DefaultEcdsaSshKeyLength;
                }

                UpdateDefaultKeyName();
            })
            .DisposeWith(Disposables);

        _canChangeKeySizeHelper = this.WhenAnyValue(vm => vm.AvailableKeySizes, vm => vm.UseSecurityKey, (sizes, useSecurityKey) => sizes.Length > 1 && !useSecurityKey)
            .ToProperty(
                this, vm => vm.CanChangeKeySize,
                initialValue: DefaultKeyType.SupportedKeySizes.Count() > 1)
            .DisposeWith(Disposables);

        this.WhenAnyValue(vm => vm.KeyName)
            .ObserveOnUiThread()
            .Subscribe(name =>
            {
                if (string.IsNullOrWhiteSpace(name)) UpdateDefaultKeyName();
            }).DisposeWith(Disposables);

        this.ValidationRule(
                e => e.KeyName,
                this.WhenAnyValue(vm => vm.KeyName, vm => vm.ChosenPath, vm => vm.KeyFormat, IsKeyFileNameAvailable),
                StringsAndTexts.AddKeyWindowFilenameError)
            .DisposeWith(Disposables);

        this.ValidationRule(
                e => e.RepeatedPassword,
                this.WhenAnyValue(vm => vm.Password, vm => vm.RepeatedPassword, (password, repeated) => (password ?? string.Empty) == (repeated ?? string.Empty)),
                StringsAndTexts.AddKeyWindowPasswordMismatch)
            .DisposeWith(Disposables);

        _canSubmitHelper = this.WhenAnyValue(vm => vm.ValidationContext.IsValid, vm => vm.IsWaitingForSecurityKey, (isValid, isWaiting) => isValid && !isWaiting)
            .ToProperty(this, vm => vm.CanSubmit)
            .DisposeWith(Disposables);
    }

    /// <summary>Whether the application can use security keys on this system.</summary>
    public bool SecurityKeysAvailable => _securityKeyService.IsAvailable;

    public static IDictionary<SshKeyType, string> DefaultKeyNames { get; } = Enum.GetValues<SshKeyType>()
        .Select(type =>
            new KeyValuePair<SshKeyType, string>(type, string.Join("_", KeyPrefix, Enum.GetName(type)!.ToLowerInvariant())))
        .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

    public static SshKeyType[] SshKeyTypes { get; } = Enum.GetValues<SshKeyType>();
    public static SshKeyFormat[] SshKeyFormats { get; } = Enum.GetValues<SshKeyFormat>();

    public IValidationContext ValidationContext { get; } = new ValidationContext();

    /// <summary>Fills the fields for a key that replaces another one.</summary>
    public void SuggestReplacement(SshKeyFile oldKey)
    {
        if (!string.IsNullOrWhiteSpace(oldKey.Comment)) Comment = oldKey.Comment;
        if (IsKeyFileNameAvailable(KeyName, ChosenPath, KeyFormat)) return;
        KeyName = FindFreeName(ChosenPath, $"{Path.WithoutKeyExtension(oldKey.FileName ?? KeyName)}_new");
    }

    /// <summary>Returns the name, with a number at the end if there is already a key with this name.</summary>
    internal static string FindFreeName(string directory, string name) =>
        Enumerable.Range(1, int.MaxValue).Select(number => number == 1 ? name : $"{name}{number}")
            .First(candidate => SshKeyFormats.All(format => IsKeyFileNameAvailable(candidate, directory, format)));

    /// <summary>Replaces an empty name or a suggested one, but never a name that the user entered.</summary>
    private void UpdateDefaultKeyName()
    {
        if (string.IsNullOrWhiteSpace(KeyName) || DefaultKeyNames.Values.Any(name => IsSuggestion(name) || IsSuggestion(name + SecurityKeySuffix)))
            KeyName = DefaultKeyNames[SelectedKeyType] + (UseSecurityKey ? SecurityKeySuffix : string.Empty);

        bool IsSuggestion(string name) => string.Equals(name, KeyName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsKeyFileNameAvailable(string? keyName, string? directory, SshKeyFormat format) =>
        !string.IsNullOrWhiteSpace(keyName)
        && !string.IsNullOrWhiteSpace(directory)
        && keyName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !format.GetKeyFilePaths(Path.Combine(directory, keyName)).Any(File.Exists);

    /// <inheritdoc />
    protected override async Task<bool> BooleanSubmitAsync(
        bool inputParameter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(_sshKeyManager);
        if (!inputParameter) return true;
        if (UseSecurityKey)
        {
            // The command is not busy while the application waits for the device, because the same command cancels.
            _ = CreateSecurityKeyAsync();
            return false;
        }

        var fullNewFilePath = Path.Combine(ChosenPath, KeyName);
        using var activity = _activities.Start(string.Format(StringsAndTexts.ActivityKeyCreating, KeyName));

        try
        {
            var genParm = new SshKeyGenerateInfo(SelectedKeyType)
            {
                KeyFormat = KeyFormat,
                KeyLength = SelectedKeySize
            };

            if (!string.IsNullOrEmpty(Password))
                genParm.Encryption = new SshKeyEncryptionAes256(
                    Password,
                    Aes256Mode.CBC,
                    genParm.KeyFormat is SshKeyFormat.PuTTYv3 ? new PuttyV3Encryption() : null);

            if (!string.IsNullOrWhiteSpace(Comment))
                genParm.Comment = Comment;

            (await _sshKeyManager.GenerateNewKey(fullNewFilePath, genParm)).ThrowIfFailure();
            activity.Succeed(string.Format(StringsAndTexts.ActivityKeyCreated, KeyName));
            return true;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error creating key");
            activity.Fail(e.KeyErrorText);
            await _messageBoxProvider.ShowKeyErrorAsync(StringsAndTexts.Error, e);
            return false;
        }
    }

    /// <summary>Creates the key on the device and closes the window. After a failure, the window stays open.</summary>
    private async Task CreateSecurityKeyAsync()
    {
        if (IsWaitingForSecurityKey) return;
        using var cancellation = new CancellationTokenSource();
        _creating = cancellation;
        IsWaitingForSecurityKey = true;
        using var activity = _activities.Start(string.Format(StringsAndTexts.ActivityKeyCreating, KeyName));
        try
        {
            var path = SshKeyFormat.OpenSSH.ChangeExtension(Path.Combine(ChosenPath, KeyName), false);
            var options = new SecurityKeyOptions(SelectedKeyType, Comment ?? string.Empty, Password ?? string.Empty, IsResident, RequiresPin);
            (await _sshKeyManager.AddSecurityKeyAsync(path, () => _securityKeyService.CreateAsync(path, options, cancellation.Token))).ThrowIfFailure();
            activity.Succeed(string.Format(StringsAndTexts.ActivityKeyCreated, KeyName));
            RequestClose();
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("The user cancelled the creation of a security key");
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error creating a security key");
            activity.Fail(e.KeyErrorText);
            await _messageBoxProvider.ShowKeyErrorAsync(StringsAndTexts.Error, e);
        }
        finally
        {
            _creating = null;
            IsWaitingForSecurityKey = false;
        }
    }

    /// <summary>Closing the window ends the attempt to create a key on a device.</summary>
    public override Task<bool> CanCloseAsync()
    {
        _creating?.Cancel();
        return Task.FromResult(true);
    }
}
