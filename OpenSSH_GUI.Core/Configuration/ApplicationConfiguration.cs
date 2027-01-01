using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using Serilog.Events;

namespace OpenSSH_GUI.Core.Configuration;

public class ApplicationConfiguration
{
    public const double MinimumFontSize = 8;
    public const double MaximumFontSize = 48;

    [JsonIgnore]
    public static readonly ApplicationConfiguration Default = new()
    {
        LookupPaths = [SshConfigFilesExtension.GetBaseSshPath()],
        PreferredTheme = ThemeVariant.Default,
        LogLevel = LogEventLevel.Warning,
        FontSize = 14,
        LoggerConfiguration = LoggerConfiguration.Default,
        GitHosts = [..GitProvider.All.Where(provider => provider.Name is "GitHub" or "GitLab").Select(provider => provider.CreateHost(provider.WebAddress!))]
    };

    [JsonIgnore]
    public static string ApplicationConfigurationPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        AppDomain.CurrentDomain.FriendlyName);

    [JsonIgnore]
    public static string ApplicationConfigurationName { get; } = Path.WithJsonExtension(AppDomain.CurrentDomain.FriendlyName.ToLowerInvariant());

    [JsonIgnore]
    public static string DefaultApplicationConfigurationFileFullPath { get; } = Path.Combine(ApplicationConfigurationPath, ApplicationConfigurationName);

    [Required]
    public required string[] LookupPaths { get; set; }

    [Required]
    public required ThemeVariant PreferredTheme { get; set; }

    [Required]
    public required LogEventLevel LogLevel { get; set; }

    [Required, Range(MinimumFontSize, MaximumFontSize)]
    public required double FontSize { get; set; }

    [Required, ValidateObjectMembers]
    public required LoggerConfiguration LoggerConfiguration { get; set; }

    /// <summary>The entries of the Git menu. The user can remove all of them.</summary>
    [Required]
    public required GitHost[] GitHosts { get; set; }

    /// <summary>The PKCS#11 library that the user chose for smart cards. Empty for the one that the application finds.</summary>
    public string SmartcardDriver { get; set; } = string.Empty;

    /// <summary>The sizes of the windows that the user resized, by the name of their class.</summary>
    public Dictionary<string, WindowSize> WindowSizes { get; set; } = [];

    /// <summary>
    ///     The keys that are being replaced, with the key that replaces them. Both are SHA-256 fingerprints without the prefix. An
    ///     entry disappears when no known server has the old key any more, so an interrupted replacement can be continued.
    /// </summary>
    public Dictionary<string, string> KeyReplacements { get; set; } = [];

    /// <summary>
    ///     Reads the settings file and repairs it if necessary, so a damaged file never prevents the start. Missing settings
    ///     get their default value. A file that cannot be read is kept as <c>.invalid</c> and replaced.
    /// </summary>
    public static ApplicationConfiguration LoadOrRepair(string path)
    {
        try
        {
            if (File.Exists(path))
                return Repair(path);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException)
        {
            File.Move(path, $"{path}.invalid", true);
        }

        Write(path, Default);
        return Default;
    }

    /// <summary>Writes the settings file and creates its directory if necessary.</summary>
    public static void Write(string path, ApplicationConfiguration configuration)
    {
        Directory.CreateIfNotExists(Path.GetDirectoryName(path));
        File.WriteAllText(path, JsonSerializer.Serialize(configuration, SourceGenerationContext.Default.ApplicationConfiguration));
    }

    private static ApplicationConfiguration Repair(string path)
    {
        var settings = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new JsonException("The settings file is empty.");
        var defaults = JsonSerializer.SerializeToNode(Default, SourceGenerationContext.Default.ApplicationConfiguration)!.AsObject();
        var missing = defaults.Where(property => settings[property.Key] is null).ToArray();
        foreach (var (name, value) in missing) settings[name] = value!.DeepClone();

        var configuration = settings.Deserialize(SourceGenerationContext.Default.ApplicationConfiguration)
                            ?? throw new JsonException("The settings file is empty.");
        var fontSize = Math.Clamp(configuration.FontSize, MinimumFontSize, MaximumFontSize);
        GitHost[] gitHosts = [..configuration.GitHosts.Where(host => host is { IsValid: true })];
        if (missing.Length == 0 && fontSize.Equals(configuration.FontSize) && gitHosts.Length == configuration.GitHosts.Length) return configuration;

        configuration.FontSize = fontSize;
        configuration.GitHosts = gitHosts;
        Write(path, configuration);
        return configuration;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true), JsonSerializable(typeof(ApplicationConfiguration)), JsonSerializable(typeof(LoggerConfiguration)), JsonSerializable(typeof(ServerKeyRecord[]))]
public partial class SourceGenerationContext : JsonSerializerContext
{
}