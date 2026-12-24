namespace Larik.Application;

/// <summary>Runs an action on the UI thread.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>
/// Replaceable background work for one owner. Only the result of the newest submitted input is
/// published, on the UI dispatcher. Disposing cancels and publishes nothing further.
/// </summary>
public interface ILatestWork<in TInput> : IDisposable
{
    void Submit(TInput input);
}
