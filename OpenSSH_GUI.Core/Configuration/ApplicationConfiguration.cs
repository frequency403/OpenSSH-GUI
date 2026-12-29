using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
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
        LoggerConfiguration = LoggerConfiguration.Default
    };

    [JsonIgnore]
    public static string ApplicationConfigurationPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        AppDomain.CurrentDomain.FriendlyName);

    [JsonIgnore]
    public static string ApplicationConfigurationName { get; } = Path.WithJsonExtension(AppDomain.CurrentDomain.FriendlyName.ToLower());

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
        if (missing.Length == 0 && fontSize.Equals(configuration.FontSize)) return configuration;

        configuration.FontSize = fontSize;
        Write(path, configuration);
        return configuration;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true), JsonSerializable(typeof(ApplicationConfiguration)), JsonSerializable(typeof(LoggerConfiguration))]
public partial class SourceGenerationContext : JsonSerializerContext
{
}