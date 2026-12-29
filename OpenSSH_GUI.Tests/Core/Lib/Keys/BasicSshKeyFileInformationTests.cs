using OpenSSH_GUI.Core.Lib.Keys;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.Keys;

public sealed class BasicSshKeyFileInformationTests : IDisposable
{
    // Expected values: ssh-keygen -lf for these keys
    private const string Ed25519Key = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
    private const string Ed25519Fingerprint = "+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU";
    private const string RsaKey =
        "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABAQDbb9gHr83PXw9ODUs2zL/ziAwHNl5TO7mt2XsJHUPCfLufWljmcLNACjkzf4y70Qctr8bYUIJQlMH5E9WMTOl4OOqZ21X5tScszloz"
        + "TFWIjm6xSVMP3rFXfQnsLpmh2UvMDjBcY5LC4tSyXr4XCVeqWRFIj/u7G9QN20SbVWz/jrhxpF+VWxLvPPJyLV1fTGfB57n2xlB0GZxXv9iGT43NlGDjx9KMv3IB8Nqo7Si+0J6NcxCN"
        + "PUm1X5CER8vGz2HIln4X5LBki47ll4AvSnNa1OrTY5rfK3i6hpOGqXatJe/7wCiZTtjB4EAJkh0QXxqwPES7YkyFjY4y7gsQ/+1D";
    private const string RsaFingerprint = "Oto0OkK4QpX97Ekh5GreGvFV2K6rU3bv9T9Av+12THE";
    private const string Ecdsa521Key =
        "ecdsa-sha2-nistp521 AAAAE2VjZHNhLXNoYTItbmlzdHA1MjEAAAAIbmlzdHA1MjEAAACFBAH7PfrQDslC1Ss+Bsq7galGtnTYGwviF6KV0bFOxSEwtL3U5lOt2jhIV513LfVFXtzD"
        + "M0Ek/KGMUwq/pUjsyGG4IgH3JwM4dtLXKuKPb2Or9WDRiBPV/wP9EZ59NRN2QFXiK+blgvdhjIJ00yHpZEQOStNaHIQ/5RQ/jKxFjzcRNiyDEA==";
    private const string Ecdsa521Fingerprint = "oYZK7tkGHTMshyUAF9tf1duqyu4dk13NHBMYQ1wKR+g";

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");

    public void Dispose() => _directory.Delete(true);

    [Theory]
    [InlineData(Ed25519Key, SshKeyType.ED25519, 256, Ed25519Fingerprint)]
    [InlineData(RsaKey, SshKeyType.RSA, 2048, RsaFingerprint)]
    [InlineData(Ecdsa521Key, SshKeyType.ECDSA, 521, Ecdsa521Fingerprint)]
    public void PublicKeyFile_ShowsTheValuesOfSshKeygen(string publicKey, SshKeyType type, int bitLength, string fingerprint)
    {
        var path = Write("id_test", "the private key is not read");
        Write("id_test.pub", $"{publicKey} alice@host with spaces\n");

        var result = Read(path);

        result.Format.ShouldBe(SshKeyFormat.OpenSSH);
        result.KeyType.ShouldBe(type);
        result.BitLength.ShouldBe(bitLength);
        result.FingerPrint.ShouldBe(fingerprint);
        result.Comment.ShouldBe("alice@host with spaces");
        result.PublicKey.ShouldBe($"{publicKey} alice@host with spaces");
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void PublicKeyFile_WithMoreLines_UsesOnlyTheFirstKey(string newLine)
    {
        var path = Write("id_test", "the private key is not read");
        Write("id_test.pub", $"{Ed25519Key} laptop{newLine}{RsaKey} other{newLine}");

        var result = Read(path);

        result.PublicKey.ShouldBe($"{Ed25519Key} laptop");
        result.Comment.ShouldBe("laptop");
    }

    [Fact]
    public void PublicKeyFile_WithoutComment_HasNoComment()
    {
        var path = Write("id_test", "the private key is not read");
        Write("id_test.pub", Ed25519Key);

        var result = Read(path);

        result.FingerPrint.ShouldBe(Ed25519Fingerprint);
        result.Comment.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SshKeyFormat.OpenSSH, SshKeyType.ED25519, null)]
    [InlineData(SshKeyFormat.OpenSSH, SshKeyType.RSA, "secret")]
    [InlineData(SshKeyFormat.PuTTYv2, SshKeyType.ED25519, null)]
    [InlineData(SshKeyFormat.PuTTYv3, SshKeyType.RSA, null)]
    [InlineData(SshKeyFormat.PuTTYv3, SshKeyType.ECDSA, "secret")]
    public void PrivateKeyFile_WithoutPassphrase_ShowsTheSameKeyAsThePublicKeyFile(SshKeyFormat format, SshKeyType type, string? passphrase)
    {
        var path = Path.Combine(_directory.FullName, format is SshKeyFormat.OpenSSH ? "id_test" : "id_test.ppk");
        var info = new SshKeyGenerateInfo(type) { Comment = "work laptop", KeyFormat = format };
        if (passphrase is not null)
            info.Encryption = new SshKeyEncryptionAes256(passphrase, Aes256Mode.CBC, format is SshKeyFormat.PuTTYv3 ? new PuttyV3Encryption() : null);
        var publicKey = SshKey.Generate(path, FileMode.CreateNew, info).ToOpenSshPublicFormat();
        var expected = Read(Write("reference", string.Empty), publicKey);

        var result = Read(path);

        result.Format.ShouldBe(format);
        result.KeyType.ShouldBe(type);
        result.FingerPrint.ShouldNotBeEmpty();
        result.FingerPrint.ShouldBe(expected.FingerPrint);
        result.BitLength.ShouldBe(expected.BitLength);
        // OpenSSH stores the comment in the encrypted part, PuTTY in the readable header.
        result.Comment.ShouldBe(format is SshKeyFormat.OpenSSH ? string.Empty : "work laptop");
        result.PublicKey.Split(' ')[..2].ShouldBe(publicKey.Split(' ')[..2]);
    }

    [Theory]
    [InlineData("onlyoneword")]
    [InlineData("ssh-ed25519 not-valid-base64!!! comment")]
    public void DamagedPublicKeyFile_ShowsNothing(string content)
    {
        var result = Read(Write("id_bad", "not a real key"), content);

        result.FingerPrint.ShouldBeEmpty();
        result.Comment.ShouldBeEmpty();
        result.PublicKey.ShouldBeEmpty();
    }

    [Fact]
    public void MissingFile_ShowsNothing() => Read(Path.Combine(_directory.FullName, "missing")).FingerPrint.ShouldBeEmpty();

    private string Write(string name, string content)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static BasicSshKeyFileInformation Read(string path, string? publicKey = null)
    {
        if (publicKey is not null) File.WriteAllText($"{path}.pub", publicKey);
        return BasicSshKeyFileInformation.FromKeyFileInfo(new SshKeyFileInformation(SshKeyFileSource.FromDisk(path)));
    }
}
