using Xunit;
using Xunit.Internal;
using Xunit.Sdk;
using Xunit.v3;

namespace OpenSSH_GUI.Tests.Headless;

/// <summary>Creates the test cases of <see cref="AvaloniaFactAttribute" />.</summary>
public sealed class AvaloniaFactDiscoverer : FactDiscoverer
{
    protected override IXunitTestCase CreateTestCase(ITestFrameworkDiscoveryOptions discoveryOptions, IXunitTestMethod testMethod,
        IFactAttribute factAttribute)
    {
        var details = TestIntrospectionHelper.GetTestCaseDetails(discoveryOptions, testMethod, factAttribute);
        return new AvaloniaTestCase(details.ResolvedTestMethod, details.TestCaseDisplayName, details.UniqueID, details.Explicit,
            details.SkipExceptions, details.SkipReason, details.SkipType, details.SkipUnless, details.SkipWhen,
            testMethod.Traits.ToReadWrite(StringComparer.OrdinalIgnoreCase), null, details.SourceFilePath, details.SourceLineNumber,
            details.Timeout);
    }
}

/// <summary>Creates the test cases of <see cref="AvaloniaTheoryAttribute" />, one for each row of data.</summary>
public sealed class AvaloniaTheoryDiscoverer : TheoryDiscoverer
{
    protected override ValueTask<IReadOnlyCollection<IXunitTestCase>> CreateTestCasesForDataRow(
        ITestFrameworkDiscoveryOptions discoveryOptions, IXunitTestMethod testMethod, ITheoryAttribute theoryAttribute,
        ITheoryDataRow dataRow, object?[] testMethodArguments, string? index)
    {
        var details = TestIntrospectionHelper.GetTestCaseDetailsForTheoryDataRow(discoveryOptions, testMethod, theoryAttribute,
            dataRow, testMethodArguments, index);
        return new ValueTask<IReadOnlyCollection<IXunitTestCase>>([
            new AvaloniaTestCase(details.ResolvedTestMethod, details.TestCaseDisplayName, details.UniqueID, details.Explicit,
                details.SkipExceptions, details.SkipReason, details.SkipType, details.SkipUnless, details.SkipWhen,
                TestIntrospectionHelper.GetTraits(testMethod, dataRow), testMethodArguments, details.SourceFilePath,
                details.SourceLineNumber, details.Timeout)
        ]);
    }

    /// <summary>xUnit calls this for data that is only known at run time. No test needs it, and such a test would not run on the dispatcher.</summary>
    protected override ValueTask<IReadOnlyCollection<IXunitTestCase>> CreateTestCasesForTheory(
        ITestFrameworkDiscoveryOptions discoveryOptions, IXunitTestMethod testMethod, ITheoryAttribute theoryAttribute)
    {
        if (theoryAttribute.Skip is not null) return base.CreateTestCasesForTheory(discoveryOptions, testMethod, theoryAttribute);
        var details = TestIntrospectionHelper.GetTestCaseDetails(discoveryOptions, testMethod, theoryAttribute);
        return new ValueTask<IReadOnlyCollection<IXunitTestCase>>([
            new ExecutionErrorTestCase(details.ResolvedTestMethod, details.TestCaseDisplayName, details.UniqueID,
                details.SourceFilePath, details.SourceLineNumber, "[AvaloniaTheory] only supports serializable data.")
        ]);
    }
}
