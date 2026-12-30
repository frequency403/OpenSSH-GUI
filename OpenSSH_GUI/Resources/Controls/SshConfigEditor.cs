using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Styling;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using AvaloniaEdit.TextMate;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace OpenSSH_GUI.Resources.Controls;

/// <summary>Text editor with line numbers, search and syntax colors for <c>ssh_config(5)</c>.</summary>
public sealed class SshConfigEditor : TextEditor
{
    private TextMate.Installation? _highlighting;

    public SshConfigEditor() : base(new AccessibleTextArea())
    {
        // user@host is no mail address here.
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        TextArea.TextView.Margin = new Thickness(5, 0);
        TextArea[!AutomationProperties.NameProperty] = this[!AutomationProperties.NameProperty];
        ActualThemeVariantChanged += (_, _) => ApplyTheme();
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(TextEditor);

    private ThemeName CurrentTheme => ActualThemeVariant == ThemeVariant.Dark ? ThemeName.DarkPlus : ThemeName.LightPlus;

    /// <summary>Opens the search and moves the focus to its text box.</summary>
    public void OpenSearch() => ApplicationCommands.Find.Execute(null, TextArea);

    /// <summary>Turns the syntax colors on. The text can be edited without them, so errors only go to <paramref name="onError" />.</summary>
    public void EnableHighlighting(Action<Exception> onError)
    {
        try
        {
            _highlighting = this.InstallTextMate(new SshConfigRegistryOptions(CurrentTheme), exceptionHandler: onError);
            _highlighting.SetGrammar(SshConfigRegistryOptions.ScopeName);
        }
        catch (Exception e)
        {
            onError(e);
        }
    }

    /// <summary>Stops the background thread that calculates the syntax colors.</summary>
    public void DisableHighlighting()
    {
        _highlighting?.Dispose();
        _highlighting = null;
    }

    private void ApplyTheme()
    {
        if (_highlighting is { RegistryOptions: SshConfigRegistryOptions options }) _highlighting.SetTheme(options.LoadTheme(CurrentTheme));
    }

    /// <summary>Adds the grammar for ssh_config to the grammars and themes of TextMateSharp.</summary>
    private sealed class SshConfigRegistryOptions(ThemeName theme) : IRegistryOptions
    {
        public const string ScopeName = "source.ssh-config";
        private const string ResourceName = "ssh-config.tmLanguage.json";
        private readonly RegistryOptions _bundled = new(theme);

        public IRawTheme GetTheme(string scopeName) => _bundled.GetTheme(scopeName);

        public IRawTheme GetDefaultTheme() => _bundled.GetDefaultTheme();

        public ICollection<string> GetInjections(string scopeName) => _bundled.GetInjections(scopeName);

        public IRawGrammar GetGrammar(string scopeName)
        {
            if (scopeName != ScopeName) return _bundled.GetGrammar(scopeName);
            using var reader = new StreamReader(typeof(SshConfigEditor).Assembly.GetManifestResourceStream(ResourceName)!);
            return GrammarReader.ReadGrammarSync(reader);
        }

        public IRawTheme LoadTheme(ThemeName name) => _bundled.LoadTheme(name);
    }

    /// <summary>AvaloniaEdit hides its text from screen readers. This text area reports it like a <c>TextBox</c>.</summary>
    private sealed class AccessibleTextArea : TextArea
    {
        /// <inheritdoc />
        protected override Type StyleKeyOverride => typeof(TextArea);

        /// <inheritdoc />
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(TextArea owner) : ControlAutomationPeer(owner), IValueProvider
        {
            public bool IsReadOnly => owner.IsReadOnly;
            public string Value => owner.Document?.Text ?? string.Empty;

            public void SetValue(string? value) => owner.Document.Text = value ?? string.Empty;

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;
        }
    }
}
