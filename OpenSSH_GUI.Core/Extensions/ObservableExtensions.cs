using ReactiveUI.Primitives.Advanced;
using ReactiveUI.Primitives.Concurrency;

namespace OpenSSH_GUI.Core.Extensions;

public static class ObservableExtensions
{
    /// <summary>
    ///     Delivers all values on the UI thread. A value that arrives on the UI thread is delivered at once, others are
    ///     posted to the dispatcher.
    /// </summary>
    /// <remarks>
    ///     <c>ObserveOn(AvaloniaScheduler.Instance)</c> always posts. Code that sets a value and reads a derived property in
    ///     the next line, such as the state of a passphrase, would then see the old value.
    /// </remarks>
    public static IObservable<T> ObserveOnUiThread<T>(this IObservable<T> source) =>
        new WitnessOnSignal<T>(source, AvaloniaScheduler.Instance, AvaloniaScheduler.Instance);
}
