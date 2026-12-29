using OpenSSH_GUI.Core.Extensions;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Extensions;

public sealed class SshKeyTypeExtensionTests
{
    [Theory]
    [InlineData(SshKeyType.ED25519, new[] { 256 })]
    [InlineData(SshKeyType.ECDSA, new[] { 256, 384, 521 })]
    public void SupportedKeySizes_FixedCurves_ListsExactlyTheSizesOfOpenSsh(SshKeyType type, int[] expected) =>
        type.SupportedKeySizes.ShouldBe(expected, ignoreOrder: true);

    // The limits for RSA depend on the cryptography library of the operating system.
    [Fact]
    public void SupportedKeySizes_Rsa_OffersTheUsualSizesOnce()
    {
        var sizes = SshKeyType.RSA.SupportedKeySizes.ToArray();

        sizes.ShouldBeUnique();
        new[] { 2048, 3072, 4096 }.ShouldBeSubsetOf(sizes);
    }
}
