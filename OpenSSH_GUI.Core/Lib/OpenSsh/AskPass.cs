using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using OpenSSH_GUI.Dialogs.Models;

namespace OpenSSH_GUI.Core.Lib.OpenSsh;

/// <summary>
///     Answers the questions of an OpenSSH program for a passphrase or a PIN. OpenSSH starts the program in <c>SSH_ASKPASS</c>
///     with the question as its argument and reads the answer from its output. This application is that program: the second
///     process passes the question through a pipe to the first one, which asks the user. So no secret is part of a command line,
///     an environment variable or a file.
/// </summary>
public sealed class AskPass : IAsyncDisposable
{
    private const string PipeVariable = "OPENSSH_GUI_ASKPASS";
    private const int ConnectTimeout = 10_000;
    private const int MaximumLength = 16 * 1024;

    private readonly Func<string, Task<SecureInputResult?>> _answer;
    private readonly CancellationTokenSource _cancelled = new();
    private readonly CancellationTokenSource _closed = new();

    /// <summary>On macOS, the path of the pipe in the temporary directory must be shorter than 104 characters.</summary>
    private readonly string _pipeName = $"openssh-gui-{RandomNumberGenerator.GetHexString(24, true)}";

    private readonly Task _listening;

    /// <param name="answer">Gets the question and returns the answer, or <see langword="null" /> if the user cancels. It is called in the current context.</param>
    public AskPass(Func<string, Task<SecureInputResult?>> answer)
    {
        _answer = answer;
        // The first pipe exists before the constructor returns, so the program cannot be faster.
        _listening = ListenAsync();
    }

    /// <summary>Whether the user cancelled a question. OpenSSH treats that like an empty answer and asks again.</summary>
    public CancellationToken Cancelled => _cancelled.Token;

    /// <summary>The environment variables for the OpenSSH program.</summary>
    /// <param name="program">The executable file of this application.</param>
    public IEnumerable<KeyValuePair<string, string>> GetEnvironment(string program) =>
    [
        new("SSH_ASKPASS", program),
        new("SSH_ASKPASS_REQUIRE", "force"),
        new(PipeVariable, _pipeName)
    ];

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _closed.CancelAsync();
        await _listening;
        _closed.Dispose();
        _cancelled.Dispose();
    }

    /// <summary>Passes the question on, if OpenSSH started this process to ask it.</summary>
    /// <returns>The exit code, or <see langword="null" /> if this is a normal start of the application.</returns>
    public static int? RunIfRequested(string[] args)
    {
        if (Environment.GetEnvironmentVariable(PipeVariable) is not { Length: > 0 } pipeName) return null;
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(ConnectTimeout);
            var question = Encoding.UTF8.GetBytes(args.FirstOrDefault() ?? string.Empty);
            Span<byte> length = stackalloc byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(length, question.Length);
            pipe.Write(length);
            pipe.Write(question);
            pipe.ReadExactly(length);
            var size = BinaryPrimitives.ReadInt32LittleEndian(length);
            if (size is < 0 or > MaximumLength) return 1;
            var answer = new byte[size + 1];
            try
            {
                pipe.ReadExactly(answer, 0, size);
                answer[size] = (byte)'\n';
                using var output = Console.OpenStandardOutput();
                output.Write(answer);
                return 0;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(answer);
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    private async Task ListenAsync()
    {
        try
        {
            while (true)
            {
                await using var pipe = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_closed.Token);
                try
                {
                    await AnswerAsync(pipe);
                }
                catch (IOException)
                {
                    // The program ended before it got the answer.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
    }

    private async Task AnswerAsync(Stream pipe)
    {
        var length = new byte[sizeof(int)];
        await pipe.ReadExactlyAsync(length, _closed.Token);
        var size = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (size is < 0 or > MaximumLength) return;
        var question = new byte[size];
        await pipe.ReadExactlyAsync(question, _closed.Token);

        using var answer = await _answer(Encoding.UTF8.GetString(question));
        BinaryPrimitives.WriteInt32LittleEndian(length, answer?.Value.Length ?? -1);
        await pipe.WriteAsync(length, _closed.Token);
        if (answer is not null) await pipe.WriteAsync(answer.Value, _closed.Token);
        await pipe.FlushAsync(_closed.Token);
        if (answer is null) await _cancelled.CancelAsync();
    }
}
