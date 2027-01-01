using System.Text;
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
public sealed partial class SshKeyFile : ReactiveObject, IDisposable
{
    private const int RecommendedRsaKeyLength = 3072;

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
    ///     Evaluates to <see langword="true" /> when OpenSSH ignores the key because other accounts can access the file.
    /// </summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isAccessibleByOthers;

    /// <summary>
    ///     Evaluates to <see langword="true" /> when the private key is on a security key (FIDO2). The file only names it, so there
    ///     is never a <see cref="PrivateKeyFile" />. Logins with the key go through the SSH agent.
    /// </summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isSecurityKey;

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

    /// <summary>Whether the file can be written again with another passphrase or in another format.</summary>
    [ObservableAsProperty]
    public partial bool CanRewrite { get; }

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
    ///     Evaluates to <see langword="true" /> when the key can be used for a login: the file exists, and it is either
    ///     unlocked or belongs to a security key.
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

    /// <summary>The length of the key in bits, 0 if it is unknown because an older key format is locked.</summary>
    [ObservableAsProperty]
    public partial int KeyLength { get; }

    /// <summary>
    ///     Evaluates to <see langword="true" /> for RSA keys that are shorter than the default of <c>ssh-keygen</c>.
    /// </summary>
    [ObservableAsProperty]
    public partial bool IsShortRsaKey { get; }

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

        _needsPasswordHelper = this.WhenAnyValue(x => x.PrivateKeyFile, x => x.IsSecurityKey, (key, isSecurityKey) => key is null && !isSecurityKey)
            .ObserveOnUiThread()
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

        _keyLengthHelper = privateKeyFileAndBasicFileInfoObservable
            .Select(tuple => tuple.Key?.Key.KeyLength ?? tuple.Information.BitLength)
            .ToProperty(this, x => x.KeyLength).DisposeWith(_disposables);

        _isShortRsaKeyHelper = this.WhenAnyValue(
                x => x.KeyType, x => x.KeyLength,
                (type, length) => type is SshKeyType.RSA && length is > 0 and < RecommendedRsaKeyLength)
            .ToProperty(this, x => x.IsShortRsaKey).DisposeWith(_disposables);

        _hashAlgorithmNameHelper = privateKeyFileAndBasicFileInfoObservable.Select(tuple =>
            Enum.TryParse<SshKeyHashAlgorithmName>(
                tuple.Key?.HostKeyAlgorithms.FirstOrDefault()?.Name ?? string.Empty,
                out var enumValue)
                ? enumValue
                : tuple.Information.HashAlgorithmName
        ).ToProperty(this, x => x.HashAlgorithmName, SshKeyHashAlgorithmName.SHA256).DisposeWith(_disposables);

        _absoluteFilePathHelper = privateKeyFileAndFileInfoObservable.Select(tuple => tuple.Information?.FullFileName)
            .ToProperty(this, obj => obj.AbsoluteFilePath).DisposeWith(_disposables);

        _isInitializedHelper = this.WhenAnyValue(
                x => x.PrivateKeyFile, x => x.IsSecurityKey, x => x.KeyFileInfo,
                (key, isSecurityKey, information) => (key is not null || isSecurityKey) && information is { Exists: true })
            .ObserveOnUiThread()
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

        _canRewriteHelper = this.WhenAnyValue(x => x.FileChangesAllowed, x => x.IsSecurityKey, (allowed, isSecurityKey) => allowed && !isSecurityKey)
            .ToProperty(this, x => x.CanRewrite).DisposeWith(_disposables);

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
    ///     The public key as one line in the format of a <c>.pub</c> file. Empty while the key is locked.
    /// </summary>
    public string PublicKey => IsSecurityKey
        ? BasicSshKeyFileInformation.PublicKey
        : PrivateKeyFile?.ToOpenSshPublicFormat() ?? string.Empty;

    /// <summary>
    ///     The entry of this key for an <c>authorized_keys</c> file.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     The key is locked.
    /// </exception>
    public AuthorizedKey AuthorizedKey => AuthorizedKey.TryParse(PublicKey)
                                          ?? throw new InvalidOperationException("The public key could not be read.");

    /// <summary>The file name. Controls such as <c>ComboBox</c> use it for their text search.</summary>
    public override string ToString() => FileName ?? string.Empty;

    /// <summary>Clears the passphrase, releases the decrypted key and ends all subscriptions.</summary>
    public void Dispose()
    {
        if (_disposables.IsDisposed) return;
        _disposables.Dispose();
        Password.Dispose();
        PrivateKeyFile?.Dispose();
        PrivateKeyFile = null;
    }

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
            PrivateKeyFile = Open(KeyFileInfo!.FullFileName, []);
            if (PrivateKeyFile is null)
                BasicSshKeyFileInformation = BasicSshKeyFileInformation.FromKeyFileInfo(KeyFileInfo);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to Initialize {className}", nameof(SshKeyFile));
            throw;
        }

        _logger.LogInformation("Reset {className} successfully", KeyFileInfo?.FileName ?? string.Empty);
    }

    /// <summary>
    ///     Reads and decrypts the key file. The decryption runs in the background, because the key derivation of an
    ///     encrypted key takes up to several hundred milliseconds. The properties change in the context of the caller.
    /// </summary>
    /// <param name="source">The key file.</param>
    /// <param name="passphrase">
    ///     The passphrase. <see langword="null" /> uses the stored one, an empty value means that the file is not encrypted.
    /// </param>
    /// <remarks>
    ///     A missing passphrase is no error, the key is then locked. After any other error, this instance is unchanged.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The key was disposed before or during the decryption.</exception>
    public async Task LoadAsync(SshKeyFileSource source, ReadOnlyMemory<byte>? passphrase = null)
    {
        try
        {
            ObjectDisposedException.ThrowIf(_disposables.IsDisposed, this);
            var keyFileInfo = new SshKeyFileInformation(source);
            var bytes = passphrase ?? Password.WrittenMemory;
            var (isSecurityKey, privateKeyFile) = await Task.Run(() => BasicSshKeyFileInformation.IsSecurityKey(keyFileInfo.FullFileName)
                ? (true, null)
                : (false, Open(keyFileInfo.FullFileName, bytes.Span)));
            if (_disposables.IsDisposed)
            {
                privateKeyFile?.Dispose();
                throw new ObjectDisposedException(nameof(SshKeyFile));
            }

            IsSecurityKey = isSecurityKey;
            KeyFileInfo = keyFileInfo;
            UpdatePermissions();
            if (passphrase is { } newPassphrase) Password.Set(newPassphrase.Span);
            var oldPrivateKeyFile = PrivateKeyFile;
            PrivateKeyFile = privateKeyFile;
            oldPrivateKeyFile?.Dispose();
            if (privateKeyFile is null && !isSecurityKey)
                _logger.LogInformation("Missing Password for keyfile {filePath}", source.AbsolutePath);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to Initialize {className}", nameof(SshKeyFile));
            throw;
        }
    }

    /// <summary>Checks again whether other accounts can access the file. OpenSSH does not read PuTTY keys, so they are left out.</summary>
    internal void UpdatePermissions()
    {
        try
        {
            IsAccessibleByOthers = KeyFileInfo is { IsOpenSshKey: true } file && KeyFilePermissions.IsAccessibleByOthers(file.FullFileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(e, "The permissions of {filePath} cannot be read", KeyFileInfo?.FullFileName);
            IsAccessibleByOthers = false;
        }
    }

    /// <returns>The decrypted key, or <see langword="null" /> if the file needs a passphrase and none was given.</returns>
    private static PrivateKeyFile? Open(string path, ReadOnlySpan<byte> passphrase)
    {
        try
        {
            return passphrase.IsEmpty ? new PrivateKeyFile(path) : new PrivateKeyFile(path, Encoding.UTF8.GetString(passphrase));
        }
        catch (Exception e) when (passphrase.IsEmpty && (e is SshPassPhraseNullOrEmptyException || IsEncryptedPkcs8(path)))
        {
            return null;
        }
    }

    /// <summary>SSH.NET decrypts these files without a passphrase as well and then reports a random decryption error.</summary>
    private static bool IsEncryptedPkcs8(string path) =>
        File.ReadLines(path).Any(line => line.StartsWith("-----BEGIN ENCRYPTED PRIVATE KEY-----", StringComparison.Ordinal));

    /// <summary>Unlocks the key with the passphrase.</summary>
    /// <returns><see langword="false" /> if the key could not be decrypted. It then stays as it was.</returns>
    public async Task<bool> SetPasswordAsync(ReadOnlyMemory<byte> password)
    {
        if (KeyFileInfo is not { Exists: true } keyFileInfo)
        {
            _logger.LogError("The key file {filePath} does not exist", KeyFileInfo?.FullFileName);
            return false;
        }

        try
        {
            await LoadAsync(keyFileInfo.KeyFileSource, password);
            return PrivateKeyFile is not null;
        }
        catch (Exception)
        {
            return false; // LoadAsync logged the error.
        }
    }
}