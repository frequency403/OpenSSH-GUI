using Avalonia.Controls;
using Avalonia.Input.Platform;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Tests.Headless;
using Shouldly;

namespace OpenSSH_GUI.Tests;

public sealed class ConfidentialClipboardExtensionsTests
{
    [AvaloniaFact]
    public async Task SetConfidentialText_KeepsTheTextAndMarksIt()
    {
        var clipboard = new Window().Clipboard.ShouldNotBeNull();

        await clipboard.SetConfidentialTextAsync("passphrase");

        (await clipboard.TryGetTextAsync()).ShouldBe("passphrase");
        (await clipboard.TryGetValueAsync(ConfidentialClipboardExtensions.ConfidentialFormat)).ShouldBe("secret"u8.ToArray());
    }
}
