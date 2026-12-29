using Avalonia.Threading;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Headless;

/// <summary>Checks that the tests really run on the dispatcher. Otherwise the UI tests could pass by accident.</summary>
public sealed class AvaloniaTestCaseTests : IAsyncLifetime
{
    public AvaloniaTestCaseTests() { Dispatcher.UIThread.CheckAccess().ShouldBeTrue(); }

    public async ValueTask InitializeAsync()
    {
        await Task.Yield();
        Dispatcher.UIThread.CheckAccess().ShouldBeTrue();
    }

    public ValueTask DisposeAsync()
    {
        Dispatcher.UIThread.CheckAccess().ShouldBeTrue();
        return ValueTask.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Fact_AfterAwait_StaysOnTheDispatcher()
    {
        await Task.Delay(1, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.CheckAccess().ShouldBeTrue();
    }

    [AvaloniaTheory]
    [InlineData("a")]
    [InlineData("b")]
    public async Task Theory_AfterAwait_StaysOnTheDispatcher(string value)
    {
        await Task.Run(() => value, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.CheckAccess().ShouldBeTrue();
        value.ShouldNotBeEmpty();
    }
}
