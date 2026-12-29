using Avalonia.Input;
using Avalonia.Input.Platform;

namespace OpenSSH_GUI.Extensions;

public static class ConfidentialClipboardExtensions
{
    /// <summary>
    ///     The format that password managers use on this system: Windows then keeps the content out of the clipboard history
    ///     and the cloud, KDE and clipboard managers for macOS do not store it.
    /// </summary>
    public static DataFormat<byte[]> ConfidentialFormat { get; } = DataFormat.CreateBytesPlatformFormat(
        OperatingSystem.IsWindows() ? "ExcludeClipboardContentFromMonitorProcessing"
        : OperatingSystem.IsMacOS() ? "org.nspasteboard.ConcealedType"
        : "x-kde-passwordManagerHint");

    /// <summary>Copies a text that clipboard managers must not store.</summary>
    public static Task SetConfidentialTextAsync(this IClipboard clipboard, string text)
    {
        var item = DataTransferItem.CreateText(text);
        // KDE checks for this value, the other systems only for the format.
        item.Set(ConfidentialFormat, "secret"u8.ToArray());
        var content = new DataTransfer();
        content.Add(item);
        return clipboard.SetDataAsync(content);
    }
}
