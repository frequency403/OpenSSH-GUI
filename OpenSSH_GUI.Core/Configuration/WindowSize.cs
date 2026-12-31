namespace OpenSSH_GUI.Core.Configuration;

/// <summary>The size that the user gave a window.</summary>
/// <param name="Width">The width for the default font size.</param>
/// <param name="Height">The height for the default font size.</param>
/// <param name="IsMaximized">Whether the window was maximized. Then the size is the one from before.</param>
public sealed record WindowSize(double Width, double Height, bool IsMaximized = false);
