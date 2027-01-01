using Microsoft.Extensions.Logging.Abstractions;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Tests.Headless;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.Keys;

public sealed class SecurityKeyFileTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");

    public void Dispose() => _directory.Delete(true);

    /// <summary>The passphrase of such a file is only needed to add the key to the agent, so the key is never locked.</summary>
    [AvaloniaTheory]
    [InlineData(SecurityKeyFiles.WithoutPassphrase, SshKeyType.ED25519, "sk-ssh-ed25519@openssh.com AAAAGnNrLXNzaC1lZDI1NTE5QG9wZW5zc2guY29tAAAAILtVt8K/gSCt2tCCUUiFx8qzWQwmY2cAv8OC934CfjSRAAAABHNzaDo=")]
    [InlineData(SecurityKeyFiles.WithPassphrase, SshKeyType.ECDSA, "sk-ecdsa-sha2-nistp256@openssh.com AAAAInNrLWVjZHNhLXNoYTItbmlzdHAyNTZAb3BlbnNzaC5jb20AAAAIbmlzdHAyNTYAAABBBEiXEpLBrTy8BsexQdPlrDpc8yLWNvkhLXLEX4wCeihZQDX83SlOKpeH4R2LSUdVwGq84BnFXF2YxGgTJIBR4QcAAAAEc3NoOg==")]
    public async Task Load_ReadsThePublicKeyAndNeedsNoPassphrase(string name, SshKeyType type, string publicKey)
    {
        using var key = new SshKeyFile(NullLogger<SshKeyFile>.Instance);

        await key.LoadAsync(SshKeyFileSource.FromDisk(await SecurityKeyFiles.CopyAsync(name, _directory.FullName)));

        key.IsSecurityKey.ShouldBeTrue();
        key.NeedsPassword.ShouldBeFalse();
        key.CanRewrite.ShouldBeFalse();
        key.KeyType.ShouldBe(type);
        key.AuthorizedKey.Line.ShouldStartWith(publicKey);
    }
}
