namespace OpenSSH_GUI.Core.Lib.ErrorReporting;

/// <summary>The ways to install the application that it can recognize at runtime.</summary>
public enum InstallationType
{
    Unknown,
    MicrosoftStore,

    /// <summary>The setup file, which winget uses too.</summary>
    WindowsSetup,
    AppImage,
    Aur,
    Flatpak
}
