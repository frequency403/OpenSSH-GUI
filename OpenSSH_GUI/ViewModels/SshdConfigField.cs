using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>A keyword of <c>sshd_config(5)</c> in the graphical editor.</summary>
/// <param name="keyword">The keyword.</param>
/// <param name="description">What it does.</param>
/// <param name="choices">The possible values, or nothing for a value that is typed.</param>
public sealed partial class SshdConfigField(string keyword, string description, params string[] choices) : ReactiveObject
{
    /// <summary>The possible values and the current one, which can be a value of a newer version of <c>sshd</c>.</summary>
    [Reactive] private IReadOnlyList<string> _choices = choices;

    /// <summary>The value that <c>sshd</c> used when the files were read.</summary>
    [Reactive] private string _effective = string.Empty;

    /// <summary>The path of the file that contains the value.</summary>
    [Reactive] private string? _source;

    /// <summary>The value in the files, or <see langword="null" /> if <c>sshd</c> uses its default.</summary>
    [Reactive] private string? _value;

    public string Keyword { get; } = keyword;
    public string Description { get; } = description;
    public bool HasChoices { get; } = choices.Length > 0;

    /// <summary>Shows the value of the files.</summary>
    public void Load(string? value, string? source)
    {
        Source = source;
        value = choices.FirstOrDefault(choice => choice.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? value;
        // The list must contain the value before it is selected.
        if (HasChoices) Choices = value is null || choices.Contains(value) ? choices : [..choices, value];
        Value = value;
    }
}
