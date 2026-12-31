using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Extensions;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>The text of the window.</summary>
/// <param name="WindowTitle">The title of the window.</param>
/// <param name="Export">The text that can be copied.</param>
/// <param name="Hint">What the user has to know about the text.</param>
/// <param name="IsConfidential">Whether clipboard managers must not store the text.</param>
public sealed record ExportContent(string WindowTitle, string Export, string? Hint = null, bool IsConfidential = false);

[UsedImplicitly]
public partial class ExportWindowViewModel(ILogger<ExportWindowViewModel> logger)
    : ViewModelBase<ExportContent>
{
    [Reactive] private string _export = string.Empty;

    [Reactive] private string? _hint;

    [Reactive] private string _windowTitle = string.Empty;

    private bool _isConfidential;

    public override ValueTask InitializeAsync(ExportContent? parameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        WindowTitle = parameters.WindowTitle;
        Export = parameters.Export;
        Hint = parameters.Hint;
        _isConfidential = parameters.IsConfidential;
        return base.InitializeAsync(parameters, cancellationToken);
    }

    protected override async Task<bool> BooleanSubmitAsync(bool inputParameter,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (inputParameter && GetTopLevel() is { Clipboard: { } clipboard })
            {
                if (_isConfidential) await clipboard.SetConfidentialTextAsync(Export);
                else await clipboard.SetValueAsync(DataFormat.Text, Export);
                await clipboard.FlushAsync();
            }
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error submitting export to clipboard");
        }

        return true;
    }
}