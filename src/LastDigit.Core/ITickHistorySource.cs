namespace LastDigit.Core;

/// <summary>
/// Downloads past ticks over a time range, independently of the live <see cref="ITickFeed"/>. Used for the Day History.
/// </summary>
public interface ITickHistorySource
{
    /// <summary>
    /// All ticks of <paramref name="symbol"/> with a quote time from <paramref name="from"/> to <paramref name="to"/>,
    /// oldest first, with last digits from the source's own pip size for the symbol.
    /// </summary>
    /// <param name="progress">Receives the number of ticks downloaded so far.</param>
    Task<IReadOnlyList<Tick>> GetTicksAsync(
        Symbol symbol,
        DateTimeOffset from,
        DateTimeOffset to,
        IProgress<int>? progress,
        CancellationToken cancellationToken);
}
