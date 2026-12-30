namespace OpenSSH_GUI.Core.Lib.Git;

/// <summary>A change of the global Git configuration.</summary>
/// <param name="Name">The name of the setting.</param>
/// <param name="Value">The new value.</param>
/// <param name="CurrentValue">The present value, or <see langword="null" /> if the setting does not exist.</param>
public sealed record GitSetting(string Name, string Value, string? CurrentValue);
