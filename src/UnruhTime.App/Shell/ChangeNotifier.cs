namespace UnruhTime.App.Shell;

/// <summary>Tells all windows that data changed (a task was started, created, edited ...) so they reload at once.</summary>
public sealed class ChangeNotifier
{
    public event EventHandler? Changed;

    public void Notify() => Changed?.Invoke(this, EventArgs.Empty);
}
