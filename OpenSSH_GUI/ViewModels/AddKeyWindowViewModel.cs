using Avalonia;
using Avalonia.Controls;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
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
    private readonly ActivityLog _activities;
    private readonly IOptionsMonitor<ApplicationConfiguration> _applicationConfigurationMonitor;
    private readonly ILogger<AddKeyWindowViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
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

    public AddKeyWindowViewModel(ILogger<AddKeyWindowViewModel> logger,
        SshKeyManager sshKeyManager,
        IOptionsMonitor<ApplicationConfiguration> applicationConfigurationMonitor,
        Application application,
        IMessageBoxProvider messageBoxProvider,
        ActivityLog activities)
    {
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
                if (DefaultKeyNames.Values.Any(keyName =>
                        string.IsNullOrWhiteSpace(KeyName) ||
                        string.Equals(keyName, KeyName, StringComparison.OrdinalIgnoreCase)))
                    if (DefaultKeyNames.TryGetValue(e, out var defaultKeyName))
                        KeyName = defaultKeyName;

                SelectedKeySize = e switch
                {
                    SshKeyType.ECDSA => SshKeyGenerateInfo.DefaultEcdsaSshKeyLength,
                    SshKeyType.ED25519 => SshKeyGenerateInfo.DefaultEd25519SshKeyLength,
                    SshKeyType.RSA => DefaultRsaKeySize,
                    _ => e.SupportedKeySizes.Max()
                };
            })
            .DisposeWith(Disposables);

        _canChangeKeySizeHelper = this.WhenAnyValue(vm => vm.AvailableKeySizes)
            .Select(e => e.Length > 1)
            .ToProperty(
                this, vm => vm.CanChangeKeySize,
                initialValue: DefaultKeyType.SupportedKeySizes.Count() > 1)
            .DisposeWith(Disposables);

        this.WhenAnyValue(vm => vm.KeyName)
            .ObserveOnUiThread()
            .Subscribe(name =>
            {
                if (string.IsNullOrWhiteSpace(name) && DefaultKeyNames.TryGetValue(SelectedKeyType, out var value))
                    KeyName = value;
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
    }

    public static IDictionary<SshKeyType, string> DefaultKeyNames { get; } = Enum.GetValues<SshKeyType>()
        .Select(type =>
            new KeyValuePair<SshKeyType, string>(type, string.Join("_", KeyPrefix, Enum.GetName(type)!.ToLowerInvariant())))
        .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

    public static SshKeyType[] SshKeyTypes { get; } = Enum.GetValues<SshKeyType>();
    public static SshKeyFormat[] SshKeyFormats { get; } = Enum.GetValues<SshKeyFormat>();

    public IValidationContext ValidationContext { get; } = new ValidationContext();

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
}