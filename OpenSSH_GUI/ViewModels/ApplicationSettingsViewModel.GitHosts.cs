using OpenSSH_GUI.Core.Lib.Git;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Edits the list of the Git hosts.</summary>
public partial class ApplicationSettingsViewModel
{
    /// <summary>The input for a new or changed host, or <see langword="null" /> while no host is edited.</summary>
    [Reactive] private GitHostForm? _gitHostForm;

    [ReactiveCommand]
    private void AddGitHost() => GitHostForm = new GitHostForm(null, _mutableConfiguration.Current.GitHosts);

    [ReactiveCommand]
    private void EditGitHost(GitHost host) => GitHostForm = new GitHostForm(host, [.._mutableConfiguration.Current.GitHosts.Where(other => other != host)]);

    [ReactiveCommand]
    private async Task RemoveGitHostAsync(GitHost host, CancellationToken cancellationToken = default)
    {
        if (GitHostForm?.Original == host) GitHostForm = null;
        await _mutableConfiguration.ExecuteConfigurationUpdateAsync(
            configuration => configuration.GitHosts = [..configuration.GitHosts.Where(other => other != host)], cancellationToken);
    }

    [ReactiveCommand]
    private async Task SubmitGitHostAsync(bool save, CancellationToken cancellationToken = default)
    {
        if (GitHostForm is not { } form) return;
        if (save)
        {
            if (form.CreateHost() is not { } host) return;
            await _mutableConfiguration.ExecuteConfigurationUpdateAsync(
                configuration =>
                {
                    var index = Array.IndexOf(configuration.GitHosts, form.Original);
                    if (index < 0) configuration.GitHosts = [..configuration.GitHosts, host];
                    else configuration.GitHosts[index] = host;
                }, cancellationToken);
        }

        GitHostForm = null;
    }
}
