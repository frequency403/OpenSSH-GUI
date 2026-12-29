using Avalonia.Headless;
using Avalonia.Threading;
using Xunit.Sdk;
using Xunit.v3;

namespace OpenSSH_GUI.Tests.Headless;

/// <summary>Runs one test, including the constructor and Dispose of its class, on the dispatcher of the headless application.</summary>
public sealed class AvaloniaTestCase : XunitTestCase, ISelfExecutingXunitTestCase
{
    [Obsolete("Called by the de-serializer")]
    public AvaloniaTestCase()
    {
    }

    public AvaloniaTestCase(IXunitTestMethod testMethod, string testCaseDisplayName, string uniqueID, bool @explicit,
        Type[]? skipExceptions, string? skipReason, Type? skipType, string? skipUnless, string? skipWhen,
        Dictionary<string, HashSet<string>> traits, object?[]? testMethodArguments, string? sourceFilePath, int? sourceLineNumber,
        int? timeout)
        : base(testMethod, testCaseDisplayName, uniqueID, @explicit, skipExceptions, skipReason, skipType, skipUnless, skipWhen,
            traits, testMethodArguments, sourceFilePath, sourceLineNumber, timeout)
    {
    }

    public async ValueTask<RunSummary> Run(ExplicitOption explicitOption, IMessageBus messageBus, object?[] constructorArguments,
        ExceptionAggregator aggregator, CancellationTokenSource cancellationTokenSource, ParallelMode parallelMode,
        ExecutionScheduler scheduler, FixtureMappingManager methodFixtureMappings)
    {
        return await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(AvaloniaTestCase).Assembly).Dispatch(async () =>
        {
            var summary = await XunitRunnerHelper.RunXunitTestCase(this, messageBus, cancellationTokenSource, parallelMode, scheduler,
                aggregator, explicitOption, constructorArguments, methodFixtureMappings);
            Dispatcher.UIThread.RunJobs();
            return summary;
        }, cancellationTokenSource.Token);
    }
}
