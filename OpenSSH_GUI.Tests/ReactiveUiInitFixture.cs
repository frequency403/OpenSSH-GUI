using Avalonia.Headless;
using OpenSSH_GUI.Tests;
using Xunit;

[assembly: AssemblyFixture(typeof(ReactiveUiInitFixture))]

namespace OpenSSH_GUI.Tests;

/// <summary>
///     Starts the headless application before the first test of the assembly. This initializes ReactiveUI,
///     which tests without a window also need. Without it, their result depends on the order of the tests.
/// </summary>
public sealed class ReactiveUiInitFixture : IAsyncLifetime
{
    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        await HeadlessUnitTestSession
            .GetOrStartForAssembly(typeof(ReactiveUiInitFixture).Assembly)
            .Dispatch(() => { }, CancellationToken.None);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() { return ValueTask.CompletedTask; }
}
