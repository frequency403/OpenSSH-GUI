using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Tests.Headless;
using ReactiveUI;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.ErrorReporting;

[Trait("Category", "UI")]
public sealed class ExceptionHandlerTests
{
    [AvaloniaFact]
    public void OnNext_ShowsTheOriginalExceptionInOneReportAtATime()
    {
        var closed = new TaskCompletionSource();
        var shown = new List<Exception>();
        var prompt = Substitute.For<IErrorReportPrompt>();
        prompt.ShowAsync(Arg.Do<Exception>(shown.Add)).Returns(closed.Task);
        using var services = new ServiceCollection().AddSingleton(prompt).BuildServiceProvider();
        var handler = new VisibleExceptionHandler(services);
        var first = new InvalidOperationException();
        var third = new FormatException();

        handler.OnNext(new UnhandledErrorException("wrapper", first));
        handler.OnNext(new TimeoutException());
        Dispatcher.UIThread.RunJobs();
        shown.ShouldBe([first]);

        closed.SetResult();
        Dispatcher.UIThread.RunJobs();
        handler.OnNext(third);
        Dispatcher.UIThread.RunJobs();
        shown.ShouldBe([first, third]);
    }

    private sealed class VisibleExceptionHandler(IServiceProvider services)
        : ExceptionHandler(NullLogger<ExceptionHandler>.Instance, services)
    {
        protected override bool IsMainWindowVisible => true;
    }
}
