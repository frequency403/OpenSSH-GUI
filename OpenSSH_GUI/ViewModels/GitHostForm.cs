using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Resources;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>
///     The input for a Git host. The provider and the web address suggest the other values. A value that the user changed is
///     no longer replaced.
/// </summary>
public sealed partial class GitHostForm : ReactiveObject
{
    private readonly IReadOnlyCollection<GitHost> _otherHosts;

    [Reactive] private string _errorText = string.Empty;
    [Reactive] private string? _hostName = string.Empty;
    [Reactive] private string? _keyPage = string.Empty;
    [Reactive] private string? _name = string.Empty;
    [Reactive] private decimal? _port = GitHost.DefaultPort;
    [Reactive] private GitProvider _provider;
    [Reactive] private string? _user = "git";
    [Reactive] private string? _webAddress = string.Empty;

    private string _suggestedAddress = string.Empty;
    private Suggestion _suggestion = new(string.Empty, string.Empty, string.Empty, GitHost.DefaultPort);

    /// <param name="original">The host to edit, or <see langword="null" /> for a new one.</param>
    /// <param name="otherHosts">The other hosts, whose names are not available.</param>
    public GitHostForm(GitHost? original, IReadOnlyCollection<GitHost> otherHosts)
    {
        Original = original;
        _otherHosts = otherHosts;
        _provider = original is null ? GitProvider.All[0] : GitProvider.Find(original.Provider);
        if (original is not null)
        {
            (_name, _hostName, _, _, _user, _) = original;
            _keyPage = original.KeyPage.AbsoluteUri;
            _port = original.Port;
            _webAddress = _provider.GetWebAddress(original.KeyPage);
            _suggestion = Suggest();
        }

        this.WhenAnyValue(form => form.Provider).Subscribe(_ => SuggestAddress());
        this.WhenAnyValue(form => form.Provider, form => form.WebAddress, form => form.KeyPage).Subscribe(_ => ApplySuggestion());
    }

    /// <summary>The host that is edited, or <see langword="null" /> for a new one.</summary>
    public GitHost? Original { get; }

    /// <summary>Whether the address of <see cref="KeyPage" /> results from the web address.</summary>
    public bool HasWebAddress => Provider.KeyPagePath is not null;

    /// <summary>Checks the input and shows the first error.</summary>
    /// <returns>The host, or <see langword="null" /> after an error.</returns>
    public GitHost? CreateHost()
    {
        var name = Name?.Trim() ?? string.Empty;
        var hostName = HostName?.Trim();
        var user = User?.Trim();
        var hasKeyPage = GitHost.TryParseWebAddress(KeyPage, out var keyPage);
        ErrorText = 0 switch
        {
            _ when !hasKeyPage => StringsAndTexts.ApplicationSettingsGitHostInvalidKeyPage,
            _ when name.Length == 0 => StringsAndTexts.ApplicationSettingsGitHostInvalidName,
            _ when _otherHosts.Any(host => name.Equals(host.Name, StringComparison.OrdinalIgnoreCase)) =>
                string.Format(StringsAndTexts.ApplicationSettingsGitHostNameExists, name),
            _ when !GitHost.IsValidHostName(hostName) => StringsAndTexts.ApplicationSettingsGitHostInvalidHostName,
            _ when !GitHost.IsValidUser(user) => StringsAndTexts.ApplicationSettingsGitHostInvalidUser,
            _ => string.Empty
        };
        return ErrorText.Length > 0 ? null : new GitHost(name, hostName!, keyPage!, Provider.Name, user!, (int?)Port ?? GitHost.DefaultPort);
    }

    /// <summary>Suggests the public website of the provider, unless it is already in the list.</summary>
    private void SuggestAddress()
    {
        this.RaisePropertyChanged(nameof(HasWebAddress));
        if (!string.IsNullOrWhiteSpace(WebAddress) && WebAddress != _suggestedAddress) return;
        _suggestedAddress = Provider.WebAddress is { } address && _otherHosts.All(host => host.HostName != address.Host)
            ? address.GetLeftPart(UriPartial.Authority)
            : string.Empty;
        WebAddress = _suggestedAddress;
    }

    private void ApplySuggestion()
    {
        var previous = _suggestion;
        var next = _suggestion = Suggest();
        if (string.IsNullOrEmpty(Name) || Name == previous.Name) Name = next.Name;
        if (string.IsNullOrEmpty(HostName) || HostName == previous.HostName) HostName = next.HostName;
        if (HasWebAddress && (string.IsNullOrEmpty(KeyPage) || KeyPage == previous.KeyPage)) KeyPage = next.KeyPage;
        if (Port is null || Port == previous.Port) Port = next.Port;
    }

    private Suggestion Suggest() => GitHost.TryParseWebAddress(HasWebAddress ? WebAddress : KeyPage, out var address)
                                    && Provider.CreateHost(address) is var host
        ? new Suggestion(host.Name, host.HostName, host.KeyPage.AbsoluteUri, host.Port)
        : new Suggestion(string.Empty, string.Empty, string.Empty, Provider.Port);

    private sealed record Suggestion(string Name, string HostName, string KeyPage, int Port);
}
