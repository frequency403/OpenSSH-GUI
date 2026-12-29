using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using SshNet.Keygen;

namespace OpenSSH_GUI.Core.Services;

public class SshKeyGenerator(ILogger<SshKeyGenerator> logger, ISshKeyFactory keyFactory, IKeyFileWriterService keyFileWriterService) : ISshKeyGenerator
{
    /// <inheritdoc />
    public async ValueTask<SshKeyFile> Generate(string fullFilePath, SshKeyGenerateInfo generateParamsInfo, bool overwrite = false)
    {
        var filePath = generateParamsInfo.KeyFormat.ChangeExtension(fullFilePath, false);
        try
        {
            // The search for the primes of an RSA key takes seconds.
            await Task.Run(async () =>
            {
                using var privateStream = new MemoryStream();
                var createdKey = SshKey.Generate(privateStream, generateParamsInfo)
                                 ?? throw new InvalidOperationException("Could not generate new key");
                await keyFileWriterService.WriteToFileInSpecificFormat(generateParamsInfo, createdKey, filePath, overwrite);
            });
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error while generating key file {filePath}", fullFilePath);
            throw;
        }

        var passphrase = Encoding.UTF8.GetBytes(generateParamsInfo.Encryption.Passphrase ?? string.Empty);
        var keyFile = keyFactory.Create();
        try
        {
            await keyFile.LoadAsync(SshKeyFileSource.FromDisk(filePath), passphrase);
            return keyFile;
        }
        catch
        {
            keyFile.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passphrase);
        }
    }
}