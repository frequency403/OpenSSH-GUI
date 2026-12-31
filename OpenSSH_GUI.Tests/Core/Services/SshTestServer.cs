using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

/// <summary>An <c>sshd</c> process that belongs to the test. Its SFTP directory is the folder <c>home</c>.</summary>
internal sealed class SshTestServer(Process process, string address) : IDisposable
{
    private const string Sshd = "/usr/sbin/sshd";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public string Address { get; } = address;
    public int ProcessId => process.Id;

    /// <summary>Ends the server together with all connections.</summary>
    public void Kill() => process.Kill(true);

    public void Dispose()
    {
        if (!process.HasExited) Kill();
        process.WaitForExit();
        process.Dispose();
    }

    /// <summary>In the CI a missing server must fail, otherwise nobody notices that these tests no longer run.</summary>
    public static void SkipIfMissing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && (File.Exists(Sshd) || Environment.GetEnvironmentVariable("CI") is not null), "Needs sshd on Linux.");
        File.Exists(Sshd).ShouldBeTrue($"{Sshd} is missing.");
    }

    public static async Task<SshTestServer> StartAsync(DirectoryInfo directory, string hostKeyPath, string authorizedKeys, string sftpOptions = "",
        string serverOptions = "")
    {
        if (Environment.IsPrivilegedProcess) Directory.CreateDirectory("/run/sshd");

        // Another process can take the free port before sshd opens it. Then sshd ends and the next port is tried.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var port = GetFreePort();
            var config = Path.Combine(directory.FullName, "sshd_config");
            await File.WriteAllTextAsync(
                config,
                $"""
                 Port {port}
                 ListenAddress 127.0.0.1
                 HostKey {hostKeyPath}
                 AuthorizedKeysFile {authorizedKeys}
                 PidFile {Path.Combine(directory.FullName, "sshd.pid")}
                 StrictModes no
                 UsePAM no
                 {serverOptions}
                 Subsystem sftp internal-sftp -d {Path.Combine(directory.FullName, "home")} {sftpOptions}
                 """, Token);
            var process = Process.Start(new ProcessStartInfo(Sshd, ["-D", "-f", config]))!;
            if (await IsListeningAsync(process, port)) return new SshTestServer(process, $"127.0.0.1:{port}");
            process.Dispose();
        }

        throw new InvalidOperationException("sshd did not start.");
    }

    public static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<bool> IsListeningAsync(Process server, int port)
    {
        for (var i = 0; i < 200 && !server.HasExited; i++)
        {
            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, Token);
                return !server.HasExited;
            }
            catch (SocketException)
            {
                await Task.Delay(50, Token);
            }
        }

        return server.HasExited ? false : throw new TimeoutException("sshd does not accept connections.");
    }
}
