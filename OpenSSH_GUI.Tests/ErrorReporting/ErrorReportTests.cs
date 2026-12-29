using System.Runtime.CompilerServices;
using System.Web;
using OpenSSH_GUI.Core.Lib.ErrorReporting;
using Renci.SshNet.Common;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.ErrorReporting;

public sealed class ErrorReportTests
{
    private const string SourceUrl = "https://github.com/frequency403/OpenSSH-GUI";

    private static readonly ErrorReportEnvironment TestEnvironment = new(
        "3.5.0", "Linux (Ubuntu, Fedora, etc.)", "Ubuntu 24.04", "X64", InstallationType.AppImage);

    private static readonly string[] Secrets =
    [
        "/home/jdoe/.ssh/id_work", @"C:\Users\jdoe\.ssh\id_work", "jdoe", "id_work", "server.example.com", "192.0.2.17",
        "SHA256:nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8", "jdoe@laptop"
    ];

    private static string SecretText => string.Join(" ", Secrets);

    [Fact]
    public void Text_HasTheSystemTheExceptionTypeAndTheMethods()
    {
        var text = new ErrorReport(TestEnvironment, Catch(() => ThrowAtDepth(2, () => new InvalidOperationException()))).Text;

        text.ShouldStartWith("Version: 3.5.0\nOperating system: Ubuntu 24.04\nArchitecture: X64\nInstallation: AppImage\n\nException: System.InvalidOperationException\n");
        text.ShouldContain($"at {typeof(ErrorReportTests).FullName}.{nameof(ThrowAtDepth)}(");
    }

    [Fact]
    public void Text_UnknownInstallation_IsLeftOut()
    {
        new ErrorReport(TestEnvironment with { Installation = InstallationType.Unknown }, new InvalidOperationException()).Text
            .ShouldNotContain("Installation");
    }

    [Fact]
    public void Report_ContainsNothingFromTheMessagesOfAnyException()
    {
        ShouldNotLeak(new AggregateException(
            SecretText,
            Catch(() => throw CreateRevealing(new SshConnectionException(SecretText))),
            Catch(() => throw new FileNotFoundException(SecretText, Secrets[0], CreateRevealing(new UnauthorizedAccessException(SecretText)))),
            new AggregateException(SecretText, new RevealingException())));
    }

    [Fact]
    public void Report_ContainsNoPathsOfSourceFiles()
    {
        var exception = Catch(() => ThrowAtDepth(3, () => new InvalidOperationException()));
        var directory = Path.GetDirectoryName(GetSourceFile())!;
        // The symbols of the tests make the normal text reveal the path.
        exception.ToString().ShouldContain(directory);

        var report = new ErrorReport(TestEnvironment, exception);

        report.Text.ShouldNotContain(directory);
        report.Text.ShouldNotContain(".cs");
        GetQuery(report)["logs"]!.ShouldNotContain(directory);
    }

    [Fact]
    public async Task Report_AsyncAndRethrownExceptions_ContainNothingFromTheMessage()
    {
        var exception = await Should.ThrowAsync<IOException>(async () =>
        {
            try
            {
                await FailAsync();
            }
            catch (InvalidOperationException e)
            {
                throw new IOException(SecretText, e);
            }
        });

        ShouldNotLeak(exception);
        new ErrorReport(TestEnvironment, exception).Text.ShouldContain(nameof(FailAsync));
    }

    [Fact]
    public void Text_ListsAllInnerExceptionsOnce()
    {
        var shared = new TimeoutException();
        var text = new ErrorReport(
            TestEnvironment,
            new AggregateException(new IOException(null, shared), new FormatException(), shared)).Text;

        text.Split('\n').Where(line => line.Contains("xception: ")).ShouldBe(
        [
            "Exception: System.AggregateException",
            "Inner exception: System.IO.IOException",
            "Inner exception: System.TimeoutException",
            "Inner exception: System.FormatException"
        ]);
    }

    [Fact]
    public void GetIssueUri_ShortReport_HoldsTheFullReport()
    {
        var report = new ErrorReport(TestEnvironment, new InvalidOperationException());

        var (uri, isShortened) = report.GetIssueUri(SourceUrl);

        isShortened.ShouldBeFalse();
        uri.AbsoluteUri.ShouldStartWith($"{SourceUrl}/issues/new?template=bug-report.yml&");
        var query = GetQuery(report);
        query["version"].ShouldBe("3.5.0");
        query["platform"].ShouldBe("Linux (Ubuntu, Fedora, etc.)");
        query["os_version"].ShouldBe("Ubuntu 24.04, X64");
        query["installation_method"].ShouldBe("AppImage");
        query["logs"].ShouldBe(report.Text);
    }

    [Fact]
    public void GetIssueUri_LongStackTrace_IsShortenedAndKeepsTheInnerException()
    {
        var inner = Catch(() => ThrowAtDepth(50, () => new TimeoutException()));
        var report = new ErrorReport(TestEnvironment, Catch(() => ThrowAtDepth(50, () => new IOException(null, inner))));

        var (uri, isShortened) = report.GetIssueUri(SourceUrl);

        isShortened.ShouldBeTrue();
        uri.AbsoluteUri.Length.ShouldBeLessThanOrEqualTo(ErrorReport.MaximumUrlLength);
        var logs = GetQuery(report)["logs"]!;
        logs.ShouldContain(nameof(ThrowAtDepth));
        logs.ShouldContain("Inner exception: System.TimeoutException");
        logs.ShouldEndWith("(shortened, the error dialog has the full report)");
        report.Text.Split(nameof(ThrowAtDepth)).Length.ShouldBeGreaterThan(100);
    }

    [Fact]
    public void GetIssueUri_ManyExceptions_StaysBelowTheLimit()
    {
        var report = new ErrorReport(
            TestEnvironment, new AggregateException(Enumerable.Range(0, 200).Select(_ => new InvalidOperationException())));

        var (uri, isShortened) = report.GetIssueUri(SourceUrl);

        isShortened.ShouldBeTrue();
        uri.AbsoluteUri.Length.ShouldBeLessThanOrEqualTo(ErrorReport.MaximumUrlLength);
    }

    [Theory]
    [InlineData(InstallationType.MicrosoftStore)]
    [InlineData(InstallationType.AppImage)]
    [InlineData(InstallationType.Aur)]
    public void GetIssueUri_FillsOnlyFieldsAndOptionsOfTheForm(InstallationType installation)
    {
        var form = File.ReadAllLines(
                Path.Combine(Path.GetDirectoryName(GetSourceFile())!, "..", "..", ".github", "ISSUE_TEMPLATE", "bug-report.yml"))
            .Select(line => line.Trim()).ToArray();
        var environment = ErrorReportEnvironment.GetCurrent("3.5.0") with { Installation = installation };
        var query = GetQuery(new ErrorReport(environment, new InvalidOperationException()));

        foreach (var field in query.AllKeys.Except(["template"]))
            form.ShouldContain($"id: {field}");
        form.ShouldContain($"- {query["platform"]}");
        form.ShouldContain($"- {query["installation_method"]}");
    }

    private static void ShouldNotLeak(Exception exception)
    {
        var report = new ErrorReport(TestEnvironment, exception);
        var uri = Uri.UnescapeDataString(report.GetIssueUri(SourceUrl).Uri.AbsoluteUri);
        foreach (var secret in Secrets)
        {
            exception.ToString().ShouldContain(secret);
            report.Text.ShouldNotContain(secret);
            uri.ShouldNotContain(secret);
        }
    }

    private static System.Collections.Specialized.NameValueCollection GetQuery(ErrorReport report) =>
        HttpUtility.ParseQueryString(report.GetIssueUri(SourceUrl).Uri.Query);

    private static Exception Catch(Action action) => Record.Exception(action).ShouldNotBeNull();

    private static Exception CreateRevealing(Exception exception)
    {
        exception.Data["path"] = SecretText;
        exception.Source = SecretText;
        exception.HelpLink = SecretText;
        return exception;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowAtDepth(int depth, Func<Exception> create)
    {
        if (depth == 0) throw create();
        ThrowAtDepth(depth - 1, create);
        GC.KeepAlive(create); // Prevents a tail call.
    }

    private static async Task FailAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException(SecretText);
    }

    private static string GetSourceFile([CallerFilePath] string path = "") => path;

    private sealed class RevealingException : Exception
    {
        public override string Message => SecretText;
        public override string StackTrace => SecretText;
        public override string ToString() => SecretText;
    }
}
