namespace LastDigit.Tests;

/// <summary>Waits (in real time) for something a background loop does.</summary>
internal static class Eventually
{
    public static async Task True(Func<bool> condition, string because, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Timed out waiting until {because}.");
            await Task.Delay(5);
        }
    }

    /// <summary>Gives a background loop time to (not) act, for asserting that something did not happen.</summary>
    public static Task Settle() => Task.Delay(100);
}
