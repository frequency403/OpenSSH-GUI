using System.Text;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Lib.Sshd;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>Runs the commands of the application on the server. All of them are constants, data goes through the standard input.</summary>
internal sealed class RemoteShell(SshClient client)
{
    /// <summary>The limit for the message after the login. The time for connecting comes on top.</summary>
    private static readonly TimeSpan LoginMessageTimeout = TimeSpan.FromSeconds(5);

    private const int MaximumLoginMessageLength = 500;

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(1);
    private static readonly string SshdConfigCommand = $"/bin/sh -c '{SshdConfigScript.Text}'";
    private static readonly string SudoSshdConfigCommand = $"sudo -S -p \"\" {SshdConfigCommand}";

    /// <summary>Whether the user of the connection has root rights, can get them without a password, or needs a password.</summary>
    public async ValueTask<RemoteRights> GetRightsAsync(CancellationToken token = default)
    {
        if ((await RunAsync("id -u", ReadOnlyMemory<byte>.Empty, token)).Output.Trim() is "0") return RemoteRights.Root;
        // -k ignores an earlier login of sudo, which could end before the next command.
        return (await RunAsync("sudo -k -n true", ReadOnlyMemory<byte>.Empty, token)).ExitCode is 0 ? RemoteRights.Sudo : RemoteRights.SudoWithPassword;
    }

    /// <summary>
    ///     Checks the password of <c>sudo</c> with a command that does nothing. Only this one attempt is made, because servers can lock
    ///     an account after several wrong passwords.
    /// </summary>
    public ValueTask<CommandOutput> CheckSudoPasswordAsync(ReadOnlyMemory<byte> password, CancellationToken token = default) =>
        RunAsync("sudo -k -S -p \"\" true", password, token);

    /// <summary>Runs <see cref="SshdConfigScript" />, which is a constant. The password and all data go through the standard input.</summary>
    /// <param name="rights">How the script gets root rights. Without a value it runs with the rights of the user.</param>
    /// <param name="input">The password line of <c>sudo</c>, if there is one, followed by the input of the script.</param>
    /// <param name="token">A token to cancel the operation.</param>
    public ValueTask<CommandOutput> RunSshdConfigScriptAsync(RemoteRights? rights, ReadOnlyMemory<byte> input, CancellationToken token = default) =>
        RunAsync(rights is RemoteRights.Sudo or RemoteRights.SudoWithPassword ? SudoSshdConfigCommand : SshdConfigCommand, input, token);

    /// <param name="command">A constant. Never insert a value into it, use <paramref name="input" />.</param>
    /// <param name="input">The standard input.</param>
    /// <param name="token">A token to cancel the operation.</param>
    private async ValueTask<CommandOutput> RunAsync(string command, ReadOnlyMemory<byte> input, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(CommandTimeout);
        using var remote = client.CreateCommand(command);
        var execution = remote.ExecuteAsync(timeout.Token);
        try
        {
            await using var stream = remote.CreateInputStream();
            await stream.WriteAsync(input, timeout.Token);
        }
        catch (Exception e) when (e is SshException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The command ended before it read everything. Its exit code tells the reason.
        }

        try
        {
            await execution;
        }
        catch (OperationCanceledException e) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The server did not finish the command in time.", e);
        }

        return new CommandOutput(remote.ExitStatus ?? -1, remote.Result, remote.Error);
    }

    /// <summary><see cref="PlatformID.Other" /> means that the server offers neither a Unix shell nor the one of Windows.</summary>
    public async ValueTask<PlatformID> GetOperatingSystemAsync(CancellationToken token = default)
    {
        using var unixCommand = client.CreateCommand("uname -s");
        await unixCommand.ExecuteAsync(token);

        if (unixCommand.ExitStatus == 0)
            return PlatformID.Unix;

        using var windowsCommand = client.CreateCommand("cmd /c ver");
        await windowsCommand.ExecuteAsync(token);

        if (windowsCommand.ExitStatus == 0 &&
            windowsCommand.Result.Contains("Windows", StringComparison.OrdinalIgnoreCase))
            return PlatformID.Win32NT;

        return PlatformID.Other;
    }

    /// <summary>
    ///     Returns what the server writes after the login before it ends the session, like <c>ssh -T</c>. For servers
    ///     such as GitHub that offer no shell.
    /// </summary>
    /// <returns>The text without control characters, or an empty text if the server does not end the session in time.</returns>
    public async ValueTask<string> GetLoginMessageAsync(CancellationToken token = default)
    {
        using var output = new MemoryStream();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = client.CreateShellNoTerminal(Stream.Null, output, output, -1);
        shell.Stopped += (_, _) => stopped.TrySetResult();
        shell.ErrorOccurred += (_, _) => stopped.TrySetResult();
        try
        {
            // Start waits for the answer of the server.
            await Task.Run(shell.Start, token);
            await stopped.Task.WaitAsync(LoginMessageTimeout, token);
        }
        catch (Exception e) when (e is TimeoutException or SshException)
        {
            // The login worked. The message can be missing or the server keeps the session open, for example with a normal shell.
        }

        // Dispose of SSH.NET fails while the session is still open.
        if (!stopped.Task.IsCompleted && shell.IsStarted) shell.Stop();

        var message = Encoding.UTF8.GetString(output.ToArray());
        return string.Concat(message.Where(c => !char.IsControl(c) || c is '\n').Take(MaximumLoginMessageLength)).Trim();
    }
}
