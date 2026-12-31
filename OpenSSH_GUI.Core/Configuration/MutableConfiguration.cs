using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenSSH_GUI.Core.Interfaces;

namespace OpenSSH_GUI.Core.Configuration;

/// <inheritdoc />
public sealed class MutableConfiguration<T> : IMutableConfiguration<T>
    where T : class
{
    private readonly ILogger<MutableConfiguration<T>> _logger;
    private readonly IOptionsMonitor<T> _options;
    private readonly IDisposable? _optionsMonitor;
    private readonly JsonFileConfigurationWriter<T> _writer;


    public MutableConfiguration(ILogger<MutableConfiguration<T>> logger,
        JsonFileConfigurationWriter<T> writer,
        IOptionsMonitor<T> options)
    {
        _logger = logger;
        _writer = writer;
        _options = options;
        _optionsMonitor = _options.OnChange(conf =>
        {
            _logger.LogDebug("Configuration changed triggered");
            ConfigurationChanged?.Invoke(this, conf);
        });
    }

    /// <inheritdoc />
    public T Current => _options.CurrentValue;

    /// <inheritdoc />
    public Task ExecuteConfigurationUpdateAsync(Action<T> update, CancellationToken ct = default) =>
        _writer.UpdateAsync(
            current =>
            {
                try
                {
                    var config = current ?? throw new InvalidOperationException("Configuration could not be read.");
                    update(config);
                    return Task.FromResult(config);
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "An error occurred while updating configuration.");
                    throw;
                }
            }, ct);

    /// <inheritdoc />
    public event EventHandler<T>? ConfigurationChanged;

    /// <inheritdoc />
    public void Dispose() { _optionsMonitor?.Dispose(); }
}