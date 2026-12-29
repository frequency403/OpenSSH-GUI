using System.Reflection;

namespace OpenSSH_GUI.Extensions;

public static class AssemblyExtensions
{
    extension(Assembly assembly)
    {
        /// <summary>Reads a value that is defined in Directory.Build.props.</summary>
        internal string GetMetadata(string key) => assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == key).Value!;
    }
}
