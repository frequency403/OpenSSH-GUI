using Avalonia;
using Avalonia.Input;

namespace OpenSSH_GUI.Resources;

/// <summary>The keyboard shortcuts of the main window, with the usual modifier key of the operating system.</summary>
public static class Shortcuts
{
    private static readonly KeyModifiers CommandModifier =
        Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;

    public static KeyGesture NewKey { get; } = new(Key.N, CommandModifier);
    public static KeyGesture Search { get; } = new(Key.F, CommandModifier);
    public static KeyGesture CopyPublicKey { get; } = new(Key.C, CommandModifier);
    public static KeyGesture Reload { get; } = new(Key.F5);
    public static KeyGesture Delete { get; } = new(Key.Delete);
}
