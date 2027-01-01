using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using Shouldly;
using SshNet.Agent;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

public sealed class SmartcardServiceTests
{
    private readonly ISshAgentService _agent = Substitute.For<ISshAgentService>();
    private readonly SmartcardService _service;

    public SmartcardServiceTests() => _service = new SmartcardService(NullLogger<SmartcardService>.Instance, _agent);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The installed <c>ssh-keygen</c> refuses a library that is not a driver. That is not the same as a reader without a card.</summary>
    [Fact]
    public async Task GetKeys_LibraryIsNoDriver_IsAnError()
    {
        var library = typeof(SmartcardServiceTests).Assembly.Location;

        (await Should.ThrowAsync<KeyOperationException>(() => _service.GetKeysAsync(library, Token))).Error.ShouldBe(KeyOperationError.SmartcardDriverFailed);
    }

    /// <summary>A second attempt with a wrong PIN could lock the card.</summary>
    [Fact]
    public async Task AddToAgent_Refused_UsesThePinOnlyOnce()
    {
        // The agent did not know the driver before.
        _agent.RemoveSmartcardAsync("driver", Arg.Any<CancellationToken>()).ThrowsAsync(new SshAgentFailureException("refused"));
        _agent.AddSmartcardAsync("driver", "1234", Arg.Any<CancellationToken>()).ThrowsAsync(new SshAgentFailureException("refused"));

        (await Should.ThrowAsync<KeyOperationException>(() => _service.AddToAgentAsync("driver", "1234"u8.ToArray(), Token)))
            .Error.ShouldBe(KeyOperationError.SmartcardRefused);

        await _agent.Received(1).AddSmartcardAsync("driver", "1234", Arg.Any<CancellationToken>());
    }

    /// <summary>The agent refuses a driver that it already has, for example after the card was connected again.</summary>
    [Fact]
    public async Task AddToAgent_RemovesTheDriverFirst()
    {
        await _service.AddToAgentAsync("driver", "1234"u8.ToArray(), Token);

        Received.InOrder(() =>
        {
            _agent.RemoveSmartcardAsync("driver", Arg.Any<CancellationToken>());
            _agent.AddSmartcardAsync("driver", "1234", Arg.Any<CancellationToken>());
        });
    }
}
