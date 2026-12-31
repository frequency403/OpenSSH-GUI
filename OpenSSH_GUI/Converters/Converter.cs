using Avalonia.Data.Converters;
using Material.Icons;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Resources;
using Renci.SshNet;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;

namespace OpenSSH_GUI.Converters;

public static class Converter
{
    private const string Windows = "Windows";
    private const string WindowsShort = "Win";

    public static FuncValueConverter<SshKeyFormat, string?> FormatToStringConverter { get; } = new(EnumToString);

    public static FuncValueConverter<SshKeyFormat, string?> FormatChangeTooltipConverter { get; } =
        new(format => string.Format(StringsAndTexts.FileInfoWindowChangeFormatTo, EnumToString(format)));

    public static FuncValueConverter<PlatformID, string?> PlatformIdToStringConverter { get; } = new(ConvertPlatformId);
    /// <summary>The name of a preset. Only <see cref="GitProvider.Other" /> is no product name.</summary>
    public static FuncValueConverter<GitProvider?, string?> GitProviderNameConverter { get; } =
        new(provider => provider == GitProvider.Other ? StringsAndTexts.ApplicationSettingsGitHostOther : provider?.Name);
    /// <summary>
    ///     Whether the connected server already has a key. The values are the <see cref="SshKeyFile.PrivateKeyFile" />, which is
    ///     missing while the key is locked, and the <see cref="ServerConnection.AuthorizedKeyBlobs" />.
    /// </summary>
    public static FuncMultiValueConverter<object?, bool> IsKeyOnServerConverter { get; } =
        new(values => values.ToArray() is [PrivateKeyFile key, IReadOnlySet<string> blobs] &&
                      AuthorizedKey.TryParse(key.ToOpenSshPublicFormat()) is { } entry && blobs.Contains(entry.Blob));

    /// <summary>A check mark for the key whose public key was just copied. The values are the key and the copied key.</summary>
    public static FuncMultiValueConverter<object?, MaterialIconKind> PublicKeyIconConverter { get; } =
        new(values => values.ToArray() is [SshKeyFile key, SshKeyFile copied] && ReferenceEquals(key, copied) ? MaterialIconKind.Check : MaterialIconKind.KeyOutline);

    public static FuncValueConverter<ThemeVariant, MaterialIconKind> ThemeIconConverter { get; } = new(variant => variant switch
    {
        ThemeVariant.Dark => MaterialIconKind.WeatherNight,
        ThemeVariant.Light => MaterialIconKind.WhiteBalanceSunny,
        _ => MaterialIconKind.ThemeLightDark
    });

    public static FuncValueConverter<ThemeVariant, string> ThemeNameConverter { get; } = new(variant => variant switch
    {
        ThemeVariant.Dark => StringsAndTexts.ApplicationSettingsThemeDark,
        ThemeVariant.Light => StringsAndTexts.ApplicationSettingsThemeLight,
        _ => StringsAndTexts.ApplicationSettingsThemeDefault
    });

    private static string? EnumToString<TEnum>(TEnum value) where TEnum : struct, Enum => Enum.GetName(value);

    private static string? ConvertPlatformId(PlatformID arg) => EnumToString(arg) is { } platformId
        ? platformId.StartsWith(WindowsShort, StringComparison.CurrentCultureIgnoreCase)
            ? Windows
            : platformId
        : null;
}