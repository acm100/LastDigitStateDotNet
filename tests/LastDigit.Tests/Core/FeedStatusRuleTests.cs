using LastDigit.Core;

namespace LastDigit.Tests.Core;

public class FeedStatusRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(ConnectionState.Disconnected, 1, FeedStatus.Down)]
    [InlineData(ConnectionState.Connecting, 1, FeedStatus.Waiting)]
    [InlineData(ConnectionState.LoadingHistory, 1, FeedStatus.Waiting)]
    [InlineData(ConnectionState.Streaming, 1, FeedStatus.Live)]
    [InlineData(ConnectionState.Streaming, 5, FeedStatus.Live)]
    [InlineData(ConnectionState.Streaming, 6, FeedStatus.Waiting)]
    public void Status_follows_connection_state_and_tick_recency(ConnectionState state, int secondsSinceTick, FeedStatus expected)
    {
        Assert.Equal(expected, FeedStatusRule.Evaluate(state, Now.AddSeconds(-secondsSinceTick), Now));
    }

    [Fact]
    public void Streaming_without_any_tick_yet_is_waiting()
    {
        Assert.Equal(FeedStatus.Waiting, FeedStatusRule.Evaluate(ConnectionState.Streaming, null, Now));
    }
}
