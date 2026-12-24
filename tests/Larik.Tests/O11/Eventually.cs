namespace Larik.Tests.O11;

/// <summary>Waits for what a module makes, which comes from another thread.</summary>
internal static class Eventually
{
    public static async Task IsAsync<T>(Func<T> read, T expected)
    {
        SpinWait.SpinUntil(() => EqualityComparer<T>.Default.Equals(read(), expected), TimeSpan.FromSeconds(5));
        await Assert.That(read()).IsEqualTo(expected);
    }

    public static async Task TrueAsync(Func<bool> holds)
    {
        SpinWait.SpinUntil(holds, TimeSpan.FromSeconds(5));
        await Assert.That(holds()).IsTrue();
    }
}
