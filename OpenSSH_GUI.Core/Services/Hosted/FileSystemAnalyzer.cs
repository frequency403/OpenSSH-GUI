using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;

namespace OpenSSH_GUI.Core.Services.Hosted;

/// <summary>Creates the missing files in <c>~/.ssh</c> before the first window opens.</summary>
public class FileSystemAnalyzer(ILogger<FileSystemAnalyzer> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        SshConfigFilesExtension.ValidateDirectories(logger);

        // sshd_config belongs to the server. An empty one would replace the defaults of the operating system.
        foreach (var path in Enum.GetValues<SshConfigFiles>().Where(file => file is not SshConfigFiles.Sshd_Config).Select(file => file.GetPathOfFile()).Where(path => !File.Exists(path)))
        {
            logger.LogInformation("Creating file {pathOfFile}", path);
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                new FileStream(path, options).Dispose();
            }
            catch (Exception e)
            {
                logger.LogError(e, "Error creating file {pathOfFile}", path);
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
