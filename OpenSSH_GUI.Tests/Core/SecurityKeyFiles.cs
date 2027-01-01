namespace OpenSSH_GUI.Tests.Core;

/// <summary>
///     Key files of security keys. They come from <c>ssh-keygen</c> with the simulated device of the OpenSSH tests
///     (<c>regress/misc/sk-dummy</c>), because SSH.NET cannot create such files. No server knows these keys.
/// </summary>
internal static class SecurityKeyFiles
{
    public const string WithoutPassphrase = "id_ed25519_sk";
    public const string WithPassphrase = "id_ecdsa_sk";
    public const string Passphrase = "secret";

    /// <returns>The path of the private key file. There is no public key file next to it.</returns>
    public static async Task<string> CopyAsync(string name, string directory)
    {
        var path = Path.Combine(directory, name);
        await using var source = typeof(SecurityKeyFiles).Assembly.GetManifestResourceStream($"OpenSSH_GUI.Tests.Assets.Testfiles.{name}")!;
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using var target = new FileStream(path, options);
        await source.CopyToAsync(target);
        return path;
    }
}
