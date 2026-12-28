using Xunit;

namespace OpenSSH_GUI.Tests;

/// <summary>
///     Tests that redirect the home directory. The variable applies to the whole process, so they must not run in
///     parallel with other tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HomeDirectoryCollection
{
    public const string Name = "Home directory";
}
