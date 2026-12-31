using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.Sshd;
using OpenSSH_GUI.SshConfig.Editing;

namespace OpenSSH_GUI.Core.Services;

/// <inheritdoc />
public sealed class SshdConfigService : ISshdConfigService
{
    private const string UnixPath = "/etc/ssh/sshd_config";
    private const int WindowsPromptDismissed = 1223; // ERROR_CANCELLED
    private const int PkexecPromptDismissed = 126;
    private const int PkexecNotPermitted = 127;
    private const string MacPromptDismissed = "(-128)"; // userCanceledErr

    private readonly ServerConnectionService _connections;
    private readonly string _localPath;
    private readonly ILogger<SshdConfigService> _logger;
    private readonly ISudoPasswordPrompt _passwordPrompt;
    private readonly string _serverPath;

    public SshdConfigService(ILogger<SshdConfigService> logger, ServerConnectionService connections, ISudoPasswordPrompt passwordPrompt)
        : this(logger, connections, passwordPrompt, SshConfigFiles.Sshd_Config.GetPathOfFile(), UnixPath)
    {
    }

    /// <summary>Uses other files than the ones of the operating system.</summary>
    public SshdConfigService(
        ILogger<SshdConfigService> logger, ServerConnectionService connections, ISudoPasswordPrompt passwordPrompt, string localPath, string serverPath)
    {
        _logger = logger;
        _connections = connections;
        _passwordPrompt = passwordPrompt;
        _localPath = localPath;
        _serverPath = serverPath;
    }

    /// <inheritdoc />
    public bool IsLocalAvailable => !FlatpakSandbox.IsActive;

    /// <inheritdoc />
    public Task<SshdConfigSession> OpenAsync(bool onServer, CancellationToken cancellationToken = default) =>
        onServer ? OpenOnServerAsync(cancellationToken)
        : OperatingSystem.IsWindows() ? OpenOnWindowsAsync(cancellationToken)
        : OpenLocalAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<SshdSettings> SaveAsync(SshdConfigSession session, IReadOnlyList<SshdConfigFile> files, CancellationToken cancellationToken = default)
    {
        var changes = session.GetChanges(files);
        if (changes.Length == 0) return session.Effective;
        try
        {
            var effective = session.Server is { } server ? await SaveOnServerAsync(session, server, changes, cancellationToken)
                : OperatingSystem.IsWindows() ? await SaveOnWindowsAsync(changes, cancellationToken)
                : await SaveLocalAsync(changes, cancellationToken);
            _logger.LogInformation("Changed {count} files of the sshd configuration", changes.Length);
            return effective;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "The sshd configuration was not changed");
            throw;
        }
    }

    private async Task<SshdConfigSession> OpenOnServerAsync(CancellationToken token)
    {
        var server = _connections.ServerConnection ?? throw new InvalidOperationException("There is no connection to a server.");
        if (!server.IsUnix) throw new SshdConfigException(SshdConfigError.NotSupported);
        RemoteRights? rights = null;
        byte[] password = [];
        var input = SshdConfigScript.CreateRead(_serverPath);
        var output = await server.Shell.RunSshdConfigScriptAsync(null, input, token);
        if (output.ExitCode is SshdConfigScript.NotReadable)
        {
            (rights, password) = await RequestRightsAsync(server, token);
            output = await server.Shell.RunSshdConfigScriptAsync(rights, (byte[])[..password, ..input], token);
        }

        ThrowOnError(output);
        var (files, effective) = SshdConfigScript.ParseOutput(output.Output);
        return new SshdConfigSession(server, files, effective)
        {
            Rights = rights,
            Password = password
        };
    }

    private async Task<SshdSettings> SaveOnServerAsync(
        SshdConfigSession session, ServerConnection server, SshdConfigScript.ChangedFile[] changes, CancellationToken token)
    {
        if (!ReferenceEquals(server, _connections.ServerConnection) || !server.IsConnected)
            throw new InvalidOperationException("The connection to the server was closed.");
        if (session.Rights is null) (session.Rights, session.Password) = await RequestRightsAsync(server, token);

        // From here on, canceling would leave a configuration behind that nobody has tested.
        var output = await RunAsync(SshdConfigScript.CreateApply(_serverPath, true, changes));
        ThrowOnError(output);
        var effective = SshdConfigScript.ParseOutput(output.Output).Effective;
        var port = GetPort(server.ConnectionCredentials.Port, session.Effective, effective);
        if (await _connections.TestCurrentLoginAsync(port, CancellationToken.None)) return effective;
        // The files can already have contained another port that only became active with the reload.
        if (effective.Ports is [var first, ..] && first != port && !effective.Ports.Contains(port) &&
            await _connections.TestCurrentLoginAsync(first, CancellationToken.None))
            return effective;

        try
        {
            output = await RunAsync(SshdConfigScript.CreateRestore(_serverPath, changes));
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The previous sshd configuration was not restored");
            throw new SshdConfigException(SshdConfigError.NotRestored, e.Message);
        }

        throw new SshdConfigException(output.ExitCode is 0 ? SshdConfigError.LockedOut : SshdConfigError.NotRestored, output.Error.Trim());

        ValueTask<CommandOutput> RunAsync(byte[] input) =>
            server.Shell.RunSshdConfigScriptAsync(session.Rights, (byte[])[..session.Password, ..input], CancellationToken.None);
    }

    /// <summary>
    ///     The port for the login test. The port of the connection stays, unless <c>sshd</c> listened on it before and no longer does. It can
    ///     also be the port of a router that forwards it.
    /// </summary>
    private static int GetPort(int current, SshdSettings before, SshdSettings after) =>
        after.Ports is [var first, ..] ports && !ports.Contains(current) && !ports.SequenceEqual(before.Ports) && (before.Ports.Count == 0 || before.Ports.Contains(current))
            ? first
            : current;

    private async Task<(RemoteRights Rights, byte[] Password)> RequestRightsAsync(ServerConnection server, CancellationToken token)
    {
        var rights = await server.Shell.GetRightsAsync(token);
        if (rights is not RemoteRights.SudoWithPassword) return (rights, []);
        using var input = await _passwordPrompt.RequestPasswordAsync(server.ConnectionString) ?? throw new OperationCanceledException("No password was entered.");
        byte[] password = [..input.Value.Span, (byte)'\n'];
        var output = await server.Shell.CheckSudoPasswordAsync(password, token);
        if (output.ExitCode is 0) return (rights, password);
        password.AsSpan().Clear();
        throw new SshdConfigException(SshdConfigError.NotPermitted, output.Error.Trim());
    }

    private async Task<SshdConfigSession> OpenLocalAsync(CancellationToken token)
    {
        var input = SshdConfigScript.CreateRead(_localPath);
        var output = await RunAsync(new ProcessStartInfo("/bin/sh", ["-c", SshdConfigScript.Text]), input, token);
        if (output.ExitCode is SshdConfigScript.NotReadable) output = await RunElevatedAsync(input, token);
        ThrowOnError(output);
        var (files, effective) = SshdConfigScript.ParseOutput(output.Output);
        return new SshdConfigSession(null, files, effective);
    }

    private async Task<SshdSettings> SaveLocalAsync(SshdConfigScript.ChangedFile[] changes, CancellationToken token)
    {
        // Without a running service there is nothing to reload.
        var output = await RunElevatedAsync(SshdConfigScript.CreateApply(_localPath, false, changes), token);
        ThrowOnError(output);
        return SshdConfigScript.ParseOutput(output.Output).Effective;
    }

    /// <summary>The operating system asks for the password. The script is a constant, and the data goes through the standard input.</summary>
    private static async Task<CommandOutput> RunElevatedAsync(byte[] input, CancellationToken token)
    {
        if (Environment.IsPrivilegedProcess) return await RunAsync(new ProcessStartInfo("/bin/sh", ["-c", SshdConfigScript.Text]), input, token);
        if (OperatingSystem.IsMacOS()) return await RunElevatedOnMacAsync(input, token);
        CommandOutput output;
        try
        {
            // Without a polkit agent, pkexec would ask in a terminal that the user may not see.
            output = await RunAsync(new ProcessStartInfo("pkexec", ["--disable-internal-agent", "/bin/sh", "-c", SshdConfigScript.Text]), input, token);
        }
        catch (Win32Exception e)
        {
            throw new SshdConfigException(SshdConfigError.NotPermitted, e.Message);
        }

        return output.ExitCode switch
        {
            PkexecPromptDismissed => throw new OperationCanceledException("The prompt for elevated rights was dismissed."),
            PkexecNotPermitted => throw new SshdConfigException(SshdConfigError.NotPermitted, output.Error.Trim()),
            _ => output
        };
    }

    /// <remarks>
    ///     <c>osascript</c> has no standard input for the command, so the data is in a file that only this account can read. The script and
    ///     the path are arguments that AppleScript quotes.
    /// </remarks>
    private static async Task<CommandOutput> RunElevatedOnMacAsync(byte[] input, CancellationToken token)
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(file, input, token);
            var output = await RunAsync(
                new ProcessStartInfo(
                    "/usr/bin/osascript",
                    [
                        "-e", "on run argv",
                        "-e", "do shell script \"/bin/sh -c \" & quoted form of item 1 of argv & \" < \" & quoted form of item 2 of argv & \" 2>&1; echo exit $?\" with administrator privileges without altering line endings",
                        "-e", "end run",
                        SshdConfigScript.Text, file
                    ]), [], token);
            if (output.ExitCode is not 0)
                throw output.Error.Contains(MacPromptDismissed, StringComparison.Ordinal)
                    ? new OperationCanceledException("The prompt for elevated rights was dismissed.")
                    : new SshdConfigException(SshdConfigError.NotPermitted, output.Error.Trim());
            // do shell script does not return the output of a command that fails.
            var text = output.Output.TrimEnd();
            var end = text.LastIndexOf("exit ", StringComparison.Ordinal);
            return new CommandOutput(int.Parse(text.AsSpan(end + "exit ".Length)), text[..end], text[..end]);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static async Task<CommandOutput> RunAsync(ProcessStartInfo startInfo, byte[] input, CancellationToken token)
    {
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.CreateNoWindow = true;
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(input, token);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The program ended before it read everything. Its exit code tells the reason.
        }

        await process.WaitForExitAsync(token);
        return new CommandOutput(process.ExitCode, await output, await error);
    }

    private async Task<SshdConfigSession> OpenOnWindowsAsync(CancellationToken token)
    {
        if (!File.Exists(_localPath)) throw new SshdConfigException(File.Exists(WindowsServer) ? SshdConfigError.NoFile : SshdConfigError.NoServer);
        try
        {
            var directory = Path.GetDirectoryName(_localPath)!;
            var main = TextContent.Read(await File.ReadAllBytesAsync(_localPath, token));
            List<(string, TextContent)> files = [(_localPath, main)];
            foreach (var pattern in SshdConfigTextEditor.GetIncludePatterns(main.Text).Select(pattern => Path.GetFullPath(pattern, directory)))
            {
                if (!Directory.Exists(Path.GetDirectoryName(pattern))) continue;
                foreach (var file in Directory.GetFiles(Path.GetDirectoryName(pattern)!, Path.GetFileName(pattern)).Order(StringComparer.Ordinal))
                    if (files.All(known => known.Item1 != file))
                        files.Add((file, TextContent.Read(await File.ReadAllBytesAsync(file, token))));
            }

            return new SshdConfigSession(null, files, await ReadEffectiveOnWindowsAsync(token));
        }
        catch (UnauthorizedAccessException e)
        {
            throw new SshdConfigException(SshdConfigError.NotPermitted, e.Message);
        }
    }

    private static string WindowsServer => Path.Combine(Environment.SystemDirectory, "OpenSSH", "sshd.exe");

    /// <summary>Only an administrator can read the host keys that <c>-T</c> checks. Versions before 9.3 do not know <c>-G</c>.</summary>
    private async Task<SshdSettings> ReadEffectiveOnWindowsAsync(CancellationToken token)
    {
        if (!File.Exists(WindowsServer)) return SshdSettings.Empty;
        foreach (var option in (string[])["-T", "-G"])
        {
            var output = await RunAsync(new ProcessStartInfo(WindowsServer, [option, "-f", _localPath]), [], token);
            if (output.ExitCode is 0) return SshdSettings.Parse(output.Output);
        }

        return SshdSettings.Empty;
    }

    /// <remarks>
    ///     An elevated process on Windows has neither a standard input nor a readable output, so the data is part of the command as Base64
    ///     and the exit code is the only result.
    /// </remarks>
    private async Task<SshdSettings> SaveOnWindowsAsync(SshdConfigScript.ChangedFile[] changes, CancellationToken token)
    {
        var payload = string.Join(
            '\n',
            [
                Convert.ToBase64String(Encoding.UTF8.GetBytes(_localPath)),
                ..changes.Select(file => $"{Convert.ToBase64String(Encoding.UTF8.GetBytes(file.Path))} :{Convert.ToBase64String(file.Old)} :{Convert.ToBase64String(file.New)}")
            ]);
        var script = SshdConfigScript.WindowsText.Insert(0, CreateWindowsPayload(payload));
        var startInfo = new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script))])
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        try
        {
            using var process = Process.Start(startInfo)!;
            await process.WaitForExitAsync(CancellationToken.None);
            ThrowOnError(new CommandOutput(process.ExitCode, string.Empty, string.Empty));
        }
        catch (Win32Exception e) when (e.NativeErrorCode is WindowsPromptDismissed)
        {
            throw new OperationCanceledException("The prompt for elevated rights was dismissed.", e);
        }
        catch (Win32Exception e)
        {
            throw new SshdConfigException(SshdConfigError.Failed, e.Message);
        }

        return await ReadEffectiveOnWindowsAsync(token);
    }

    /// <summary>The length of a command line is limited, so the data is compressed.</summary>
    private static string CreateWindowsPayload(string payload)
    {
        using var compressed = new MemoryStream();
        using (var stream = new DeflateStream(compressed, CompressionLevel.SmallestSize)) stream.Write(Encoding.ASCII.GetBytes(payload));
        return $"""
                $stream = New-Object IO.Compression.DeflateStream((New-Object IO.MemoryStream(,[Convert]::FromBase64String('{Convert.ToBase64String(compressed.ToArray())}'))), [IO.Compression.CompressionMode]::Decompress)
                $payload = (New-Object IO.StreamReader($stream)).ReadToEnd()

                """;
    }

    private static void ThrowOnError(CommandOutput output)
    {
        if (output.ExitCode is 0) return;
        throw new SshdConfigException(
            output.ExitCode switch
            {
                SshdConfigScript.NoServer => SshdConfigError.NoServer,
                SshdConfigScript.NoFile => SshdConfigError.NoFile,
                SshdConfigScript.Conflict => SshdConfigError.Conflict,
                SshdConfigScript.Rejected => SshdConfigError.Rejected,
                SshdConfigScript.NotReloaded => SshdConfigError.NotReloaded,
                SshdConfigScript.NotReadable => SshdConfigError.NotPermitted,
                _ => SshdConfigError.Failed
            }, output.Error.Trim());
    }
}
