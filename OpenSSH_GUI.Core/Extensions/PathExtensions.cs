using System.Diagnostics.CodeAnalysis;

namespace OpenSSH_GUI.Core.Extensions;

public static class PathExtensions
{
    /// <summary>
    ///     Represents the file extension for JSON files.
    /// </summary>
    public const string JsonExtension = "json";

    /// <summary>
    ///     Represents the file extension used for log files.
    /// </summary>
    public const string LogExtension = "log";

    /// <summary>
    ///     Represents the file extension for OpenSSH Public Key format.
    /// </summary>
    public const string OpenSshPublicKeyFileExtension = "pub";

    /// <summary>
    ///     Represents the file extension used for PuTTY private key files.
    /// </summary>
    public const string PuttyKeyFileExtension = "ppk";

    extension(Path)
    {
        /// <summary>
        ///     Appends the ".json" extension to the specified base file name.
        /// </summary>
        /// <param name="baseName">The base file name to which the ".json" extension will be added.</param>
        /// <returns>A string representing the file name with the ".json" extension appended.</returns>
        public static string WithJsonExtension(string baseName)
            => Path.ChangeExtension(baseName, JsonExtension);

        /// <summary>
        ///     Appends the ".log" file extension to the specified base file name.
        /// </summary>
        /// <param name="baseName">The base file name for which the ".log" extension should be added.</param>
        /// <returns>A string representing the base file name combined with the ".log" extension.</returns>
        public static string WithLogExtension(string baseName)
            => Path.ChangeExtension(baseName, LogExtension);

        /// <summary>
        ///     Appends the OpenSSH Public Key file extension to the specified base file name.
        /// </summary>
        /// <param name="baseName">The base name of the file to which the extension will be appended.</param>
        /// <returns>The modified file name with the OpenSSH Public Key file extension.</returns>
        public static string WithOpenSshPublicKeyExtension(string baseName)
            => $"{Path.WithoutKeyExtension(baseName)}.{OpenSshPublicKeyFileExtension}";

        /// <summary>Gets the file in which <c>ssh</c> looks for the certificate of a private key.</summary>
        /// <param name="privateKeyPath">The path or name of the private key.</param>
        public static string WithCertificateExtension(string privateKeyPath)
            => $"{privateKeyPath}-cert.{OpenSshPublicKeyFileExtension}";

        /// <summary>
        ///     Changes the file extension of the given base name to the PuTTY private key extension (.ppk).
        /// </summary>
        /// <param name="baseName">The base name of the file whose extension will be changed.</param>
        /// <returns>The file name with the PuTTY private key file extension (.ppk).</returns>
        [SuppressMessage("ReSharper", "InconsistentNaming")]
        public static string WithPuTTYKeyExtension(string baseName)
            => $"{Path.WithoutKeyExtension(baseName)}.{PuttyKeyFileExtension}";

        /// <summary>
        ///     Removes ".pub" or ".ppk" from the end. Other dots belong to the name, for example in "server.example.com".
        /// </summary>
        /// <param name="path">The path or name of a key file.</param>
        /// <returns>The path without the extension of a key file.</returns>
        public static string WithoutKeyExtension(string path)
        {
            foreach (var extension in (string[])[$".{OpenSshPublicKeyFileExtension}", $".{PuttyKeyFileExtension}"])
                if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    return path[..^extension.Length];
            return path;
        }

        /// <summary>Compares paths in the way the file system of this operating system does.</summary>
        public static StringComparer FileSystemComparer => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        /// <summary>
        ///     Determines whether the provided file path has a JSON file extension.
        ///     The comparison is performed in a case-insensitive manner.
        /// </summary>
        /// <param name="path">The file path to evaluate.</param>
        /// <returns><c>true</c> if the file path ends with the ".json" extension; otherwise <c>false</c>.</returns>
        public static bool IsJson(string path)
            => path.EndsWith(JsonExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        ///     Determines whether the given path represents a PuTTY private key file (.ppk).
        ///     Comparison is performed case-insensitively.
        /// </summary>
        /// <param name="path">The file path to check.</param>
        /// <returns><c>true</c> if the path ends with the PuTTY key file extension; otherwise <c>false</c>.</returns>
        [SuppressMessage("ReSharper", "InconsistentNaming")]
        public static bool IsPuTTYKey(string path)
            => path.EndsWith($".{PuttyKeyFileExtension}", StringComparison.OrdinalIgnoreCase);
    }

    extension(Directory)
    {
        /// <summary>
        ///     Creates a directory at the specified path if it does not already exist.
        ///     Automatically ensures that the directory structure exists.
        /// </summary>
        /// <param name="path">The full path of the directory to create.</param>
        public static void CreateIfNotExists(string? path)
        {
            if (!Directory.Exists(path) && !string.IsNullOrWhiteSpace(path))
                Directory.CreateDirectory(path);
        }
    }
}
