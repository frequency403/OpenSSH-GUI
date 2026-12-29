using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Security;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using SshNet.Keygen.SshKeyEncryption;

namespace OpenSSH_GUI.Core.Lib.Keys;

/// <summary>
///     Represents an SSH key file used in the OpenSSH GUI application, encapsulating properties
///     and functionality for managing SSH keys.
/// </summary>
public sealed partial record SshKeyFile : ReactiveRecord, IDisposable, IAsyncDisposable
{
    private readonly MultipleDisposable _disposables = new();

    /// <summary>
    ///     A logger instance used for logging events and diagnostic information
    ///     related to the operations and state within the <see cref="SshKeyFile" /> class.
    /// </summary>
    private readonly ILogger<SshKeyFile> _logger;

    /// <summary>
    ///     Gets the absolute file path of the SSH key file, projected from <see cref="KeyFileInfo" />.
    /// </summary>
    [ObservableAsProperty]
    public partial string? AbsoluteFilePath { get; }

    /// <summary>
    ///     The basic key file information extracted by <c>ssh-keygen</c> or the file itself in case of a PuTTy key.
    /// </summary>
    [Reactive] private BasicSshKeyFileInformation _basicSshKeyFileInformation;

    /// <summary>
    ///     Holds the comment embedded in the SSH key, derived from either the loaded
    ///     <see cref="PrivateKeyFile" /> or the <see cref="BasicSshKeyFileInformation" />.
    /// </summary>
    [ObservableAsProperty]
    public partial string Comment { get; }

    [ObservableAsProperty]
    public partial bool FileChangesAllowed { get; }

    /// <summary>
    ///     Gets the file name (without directory) of the SSH key file, projected from <see cref="KeyFileInfo" />.
    /// </summary>
    [ObservableAsProperty]
    public partial string? FileName { get; }

    /// <summary>
    ///     Holds the raw fingerprint hash of the SSH key, derived from either the loaded
    ///     <see cref="PrivateKeyFile" /> or the <see cref="BasicSshKeyFileInformation" />.
    /// </summary>
    [ObservableAsProperty]
    public partial string Fingerprint { get; }

    /// <summary>
    ///     Gets the current on-disk format of the SSH key file (e.g. OpenSSH or PuTTY),
    ///     projected from <see cref="KeyFileInfo" />.
    /// </summary>
    [ObservableAsProperty]
    public partial SshKeyFormat? Format { get; }

    /// <summary>
    ///     Indicates the hash algorithm (e.g. SHA256, MD5) used for the key's fingerprint,
    ///     resolved from the host key algorithms of the loaded <see cref="PrivateKeyFile" />
    ///     or from <see cref="BasicSshKeyFileInformation" />.
    /// </summary>
    [ObservableAsProperty]
    public partial SshKeyHashAlgorithmName HashAlgorithmName { get; }

    /// <summary>
    ///     Evaluates to <see langword="true" /> when both a valid <see cref="PrivateKeyFile" />
    ///     is loaded and the associated <see cref="KeyFileInfo" /> exists on disk.
    /// </summary>
    [ObservableAsProperty]
    public partial bool IsInitialized { get; }

    /// <summary>
    ///     Evaluates to <see langword="true" /> when the current key file format is not
    ///     <see cref="SshKeyFormat.OpenSSH" />, indicating a PuTTY-compatible key format.
    /// </summary>
    [ObservableAsProperty]
    public partial bool IsPuttyKey { get; }

    /// <summary>
    ///     Holds metadata information about the associated SSH key file, such as file path, name,
    ///     format, and available formats for conversion. Provides access to details about the
    ///     primary key file and related files, such as public key files.
    /// </summary>
    [Reactive] private SshKeyFileInformation? _keyFileInfo;

    /// <summary>
    ///     Provides access to the collection of associated key files (e.g. private and public)
    ///     for the current SSH key, projected from <see cref="KeyFileInfo" />.
    ///     Returns an empty array when no files are associated.
    /// </summary>
    [ObservableAsProperty]
    public partial FileInfo[] KeyFiles { get; }

    /// <summary>
    ///     Represents the cryptographic algorithm of the key (e.g. RSA, ECDSA, ED25519),
    ///     resolved from the loaded <see cref="PrivateKeyFile" /> or <see cref="BasicSshKeyFileInformation" />.
    /// </summary>
    [ObservableAsProperty]
    public partial SshKeyType KeyType { get; }

    /// <summary>
    ///     Indicates whether the associated SSH key file requires a password to access.
    /// </summary>
    [ObservableAsProperty]
    public partial bool NeedsPassword { get; }

    /// <summary>
    ///     Represents a password container for an SSH key file, encapsulating related
    ///     password properties and operations while supporting password validation.
    /// </summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private SshKeyFilePassword _password = new();

    /// <summary>
    ///     Represents the underlying private key file used to interact with SSH-related
    ///     operations, including authentication and cryptographic functions.
    /// </summary>
    [Reactive] private PrivateKeyFile? _privateKeyFile;

    /// <summary>
    ///     Initializes a new instance of <see cref="SshKeyFile" />, wires up all reactive
    ///     observable property pipelines.
    /// </summary>
    /// <param name="logger">
    ///     An <see cref="ILogger{SshKeyFile}" /> used for diagnostic output throughout the
    ///     lifetime of this instance.
    /// </param>
    public SshKeyFile(ILogger<SshKeyFile> logger)
    {
        _logger = logger;

        var privateKeyFileAndBasicFileInfoObservable = this
            .WhenAnyValue(x => x.PrivateKeyFile, x => x.BasicSshKeyFileInformation, (key, information) => (Key: key, Information: information))
            .ObserveOnUiThread();

        var privateKeyFileAndFileInfoObservable = this
            .WhenAnyValue(x => x.PrivateKeyFile, x => x.KeyFileInfo, (key, information) => (Key: key, Information: information))
            .ObserveOnUiThread();

        _needsPasswordHelper = privateKeyFileAndBasicFileInfoObservable.Select(tuple => tuple.Key == null)
            .ToProperty(this, x => x.NeedsPassword).DisposeWith(_disposables);

        _fingerprintHelper = privateKeyFileAndBasicFileInfoObservable.Select(tuple => GetFingerprint(tuple))
            .ToProperty(this, x => x.Fingerprint, string.Empty).DisposeWith(_disposables);

        _commentHelper = privateKeyFileAndBasicFileInfoObservable
            .Select(tuple => tuple.Key?.Key.Comment ?? tuple.Information.Comment)
            .ToProperty(this, x => x.Comment, SshKeyGenerateInfo.DefaultSshKeyComment).DisposeWith(_disposables);

        _keyTypeHelper = privateKeyFileAndBasicFileInfoObservable.Select(tuple =>
            tuple.Key?.Key switch
            {
                EcdsaKey => SshKeyType.ECDSA,
                ED25519Key => SshKeyType.ED25519,
                RsaKey => SshKeyType.RSA,
                _ => tuple.Information.KeyType
            }).ToProperty(this, x => x.KeyType, SshKeyType.RSA).DisposeWith(_disposables);

        _hashAlgorithmNameHelper = privateKeyFileAndBasicFileInfoObservable.Select(tuple =>
            Enum.TryParse<SshKeyHashAlgorithmName>(
                tuple.Key?.HostKeyAlgorithms.FirstOrDefault()?.Name ?? string.Empty,
                out var enumValue)
                ? enumValue
                : tuple.Information.HashAlgorithmName
        ).ToProperty(this, x => x.HashAlgorithmName, SshKeyHashAlgorithmName.SHA256).DisposeWith(_disposables);

        _absoluteFilePathHelper = privateKeyFileAndFileInfoObservable.Select(tuple => tuple.Information?.FullFileName)
            .ToProperty(this, obj => obj.AbsoluteFilePath);

        _isInitializedHelper = privateKeyFileAndFileInfoObservable
            .Select(tuple => tuple.Key is not null && tuple.Information is { Exists: true })
            .ToProperty(this, x => x.IsInitialized).DisposeWith(_disposables);

        _isPuttyKeyHelper = privateKeyFileAndFileInfoObservable
            .Select(tuple => tuple.Information?.CurrentFormat is not SshKeyFormat.OpenSSH)
            .ToProperty(this, x => x.IsPuttyKey).DisposeWith(_disposables);

        _keyFilesHelper = privateKeyFileAndFileInfoObservable
            .Select(tuple => tuple.Information?.Files.Where(file => file.Exists).ToArray() ?? [])
            .ToProperty(this, x => x.KeyFiles, []).DisposeWith(_disposables);

        _fileNameHelper = privateKeyFileAndFileInfoObservable.Select(tuple => tuple.Information?.FileName)
            .ToProperty(this, x => x.FileName).DisposeWith(_disposables);

        _formatHelper = privateKeyFileAndFileInfoObservable.Select(tuple => tuple.Information?.CurrentFormat)
            .ToProperty(this, x => x.Format).DisposeWith(_disposables);

        _fileChangesAllowedHelper = this.WhenAnyValue(
                vm => vm.NeedsPassword,
                vm => vm.Password,
                vm => vm.KeyFileInfo,
                (needsPassword, password, keyFileInfo) =>
                    keyFileInfo is { KeyFileSource.ProvidedByConfig: false } &&
                    (!needsPassword || password.IsValid))
            .ObserveOnUiThread()
            .ToProperty(this, x => x.FileChangesAllowed).DisposeWith(_disposables);

        this.WhenAnyValue(vm => vm.KeyFileInfo)
            .ObserveOnUiThread()
            .Subscribe(keyFileInfo =>
            {
                try
                {
                    if (keyFileInfo is not null)
                        BasicSshKeyFileInformation = BasicSshKeyFileInformation.FromKeyFileInfo(keyFileInfo);
                }
                catch (FileNotFoundException)
                {
                }
                catch (Exception e)
                {
                    logger.LogInformation(e, "Failed to extract key information");
                }
            })
            .DisposeWith(_disposables);
    }

    /// <summary>
    ///     Represents the authorized key associated with an SSH key file.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when the SSH key file is not initialized.
    /// </exception>
    public AuthorizedKey AuthorizedKey
    {
        get
        {
            if (PrivateKeyFile is { } privateKeyFile)
                return AuthorizedKey.TryParse(privateKeyFile.ToOpenSshPublicFormat())
                       ?? throw new InvalidOperationException("The public key could not be read.");
            throw new InvalidOperationException("SshKeyFile not initialized.");
        }
    }

    /// <summary>The file name. Controls such as <c>ComboBox</c> use it for their text search.</summary>
    /// <remarks>
    ///     The generated method of the record reads every public property. <see cref="AuthorizedKey" /> throws while the key
    ///     is locked.
    /// </remarks>
    public override string ToString() => FileName ?? string.Empty;

    /// <summary>
    ///     Asynchronously releases the unmanaged resources used by the SshKeyFile instance
    ///     and optionally releases the managed resources.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        _disposables.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Clears the passphrase, releases the decrypted key and ends all subscriptions.</summary>
    public void Dispose()
    {
        if (_disposables.IsDisposed) return;
        _disposables.Dispose();
        Password.Dispose();
        PrivateKeyFile?.Dispose();
        PrivateKeyFile = null;
    }

    /// <summary>
    ///     Implicit conversion to the underlying <see cref="Renci.SshNet.PrivateKeyFile" />.
    /// </summary>
    public static implicit operator PrivateKeyFile?(SshKeyFile sshKeyFile) => sshKeyFile.PrivateKeyFile;

    /// <summary>Older key formats contain no readable public key, so the fingerprint comes from the decrypted key.</summary>
    private static string GetFingerprint((PrivateKeyFile? Key, BasicSshKeyFileInformation? Information) source) => source switch
    {
        { Information.FingerPrint: { Length: > 0 } fingerprint } => fingerprint,
        { Key.HostKeyAlgorithms: { Count: > 0 } algorithms } => PublicKeyText.GetFingerprint(algorithms.First().Data),
        _ => string.Empty
    };

    /// <summary>
    ///     Resets the state of the current SSH key file instance, clearing any previously set password,
    ///     and reinitializing the associated private key file to its initial state.
    ///     If the associated key file requires a password to decrypt but no password is set,
    ///     the method updates the state to indicate that a password is needed and attempts to
    ///     extract key metadata for further operations. Logs errors and rethrows exceptions
    ///     in case of unexpected failures during the reset process.
    /// </summary>
    public void Reset()
    {
        try
        {
            PrivateKeyFile?.Dispose();
            PrivateKeyFile = null;
            Password.Clear();
            PrivateKeyFile = new PrivateKeyFile(KeyFileInfo!.FullFileName);
        }
        catch (SshPassPhraseNullOrEmptyException)
        {
            if (KeyFileInfo is not null)
                BasicSshKeyFileInformation = BasicSshKeyFileInformation.FromKeyFileInfo(KeyFileInfo);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to Initialize {className}", nameof(SshKeyFile));
            throw;
        }

        _logger.LogInformation("Reset {className} successfully", KeyFileInfo?.FileName ?? string.Empty);
    }

    public void Load(SshKeyFileSource source)
    {
        try
        {
            KeyFileInfo = new SshKeyFileInformation(source);
            PrivateKeyFile = Password.IsValid
                ? new PrivateKeyFile(KeyFileInfo.FullFileName, Password.GetPasswordString())
                : new PrivateKeyFile(KeyFileInfo.FullFileName);
        }
        catch (SshPassPhraseNullOrEmptyException passPhraseNullOrEmptyException)
        {
            _logger.LogInformation(
                passPhraseNullOrEmptyException, "Missing Password for keyfile {filePath}",
                source.AbsolutePath);
            if (KeyFileInfo is not null)
                BasicSshKeyFileInformation = BasicSshKeyFileInformation.FromKeyFileInfo(KeyFileInfo);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to Initialize {className}", nameof(SshKeyFile));
            throw;
        }
    }

    /// <summary>
    ///     Loads an SSH key file from the specified file path and initializes it,
    ///     optionally using the provided passphrase for decryption.
    /// </summary>
    /// <param name="keyFileSource">The SSH key file source from with the file is to be loaded.</param>
    /// <param name="passPhrase">
    ///     An optional passphrase for the key file, used to unlock encrypted private keys.
    /// </param>
    public void Load(SshKeyFileSource keyFileSource, ReadOnlySpan<byte> passPhrase)
    {
        try
        {
            Password.Set(passPhrase);
            Load(keyFileSource);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to Initialize {className}", nameof(SshKeyFile));
            throw;
        }
    }

    /// <summary>
    ///     Sets the password for the SSH key file by loading the key file using the provided password.
    /// </summary>
    /// <param name="password">A read-only memory block containing the password to initialize the SSH key file.</param>
    /// <returns>
    ///     A boolean value indicating whether the password was successfully set.
    /// </returns>
    public bool SetPassword(ReadOnlySpan<byte> password)
    {
        try
        {
            if (KeyFileInfo is not { Exists: true })
                throw new FileNotFoundException("SshKeyFile not found", KeyFileInfo?.FileName);
            Load(KeyFileInfo.KeyFileSource, password);
            return true;
        }
        catch (SshPassPhraseNullOrEmptyException)
        {
            _logger.LogWarning("Missing Password for keyfile {filePath}", KeyFileInfo?.FullFileName);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to Initialize {className}", nameof(SshKeyFile));
        }

        return false;
    }
}