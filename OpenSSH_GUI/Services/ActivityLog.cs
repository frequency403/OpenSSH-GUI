using System.Collections.ObjectModel;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.Services;

public enum ActivityState
{
    Running,
    Succeeded,
    Failed
}

/// <summary>
///     What the application did since its start, for the status bar of the main window. It is only in memory and can only be
///     used on the UI thread. The texts must never contain passphrases, passwords or the content of keys.
/// </summary>
public sealed partial class ActivityLog : ReactiveObject
{
    private const int MaximumEntries = 100;

    private readonly ObservableCollection<Activity> _entries = [];

    /// <summary>The activity for the status bar: the one that is running, otherwise the last one.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private Activity? _current;

    public ActivityLog() => Entries = new ReadOnlyObservableCollection<Activity>(_entries);

    /// <summary>All activities, the newest first.</summary>
    public ReadOnlyObservableCollection<Activity> Entries { get; }

    /// <summary>Adds an activity that takes time. Without a result, it disappears when it is disposed, for example after a cancellation.</summary>
    /// <param name="text">What the application is doing.</param>
    public Activity Start(string text)
    {
        var activity = new Activity(this, text);
        _entries.Insert(0, activity);
        if (_entries.Count > MaximumEntries) _entries.RemoveAt(MaximumEntries);
        UpdateCurrent();
        return activity;
    }

    /// <summary>Adds an activity that is already done.</summary>
    public void AddSuccess(string text) => Start(text).Succeed(text);

    /// <summary>Adds an activity that failed. The user still gets a dialog, because the status bar is easy to miss.</summary>
    public void AddFailure(string text, string? reason = null) => Start(text).Fail(reason);

    /// <summary>Moves the activity to the top, so that the entries are sorted by the time they show.</summary>
    internal void OnFinished(Activity activity)
    {
        if (_entries.IndexOf(activity) is > 0 and var index) _entries.Move(index, 0);
        UpdateCurrent();
    }

    internal void Remove(Activity activity)
    {
        _entries.Remove(activity);
        UpdateCurrent();
    }

    private void UpdateCurrent() => Current = _entries.FirstOrDefault(entry => entry.State is ActivityState.Running) ?? _entries.FirstOrDefault();
}

/// <summary>An entry of the <see cref="ActivityLog" />.</summary>
public sealed partial class Activity : ReactiveObject, IDisposable
{
    private readonly ActivityLog _log;

    [Reactive(SetModifier = AccessModifier.Private)]
    private ActivityState _state;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _text;

    /// <summary>When the activity started or, after that, when it ended.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private DateTime _time = DateTime.Now;

    internal Activity(ActivityLog log, string text)
    {
        _log = log;
        _text = text;
    }

    /// <param name="text">What the application did.</param>
    public void Succeed(string text) => Finish(ActivityState.Succeeded, text);

    /// <param name="reason">Is added to the text.</param>
    public void Fail(string? reason) => Finish(ActivityState.Failed, reason is null ? Text : $"{Text}: {reason}");

    public void Dispose()
    {
        if (State is ActivityState.Running) _log.Remove(this);
    }

    private void Finish(ActivityState state, string text)
    {
        Text = text;
        Time = DateTime.Now;
        State = state;
        _log.OnFinished(this);
    }
}
