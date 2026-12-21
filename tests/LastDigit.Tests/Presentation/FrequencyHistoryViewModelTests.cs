using LastDigit.Core;
using LastDigit.Presentation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Presentation;

public sealed class FrequencyHistoryViewModelTests : IDisposable
{
    private static readonly Symbol R100 = new("R_100", "Volatility 100 Index", new PipSize(2));
    private static readonly Symbol R10 = new("R_10", "Volatility 10 Index", new PipSize(3));
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Now);
    private readonly FakeTickFeed _feed = new() { Symbols = () => [R10, R100] };
    private readonly FakeTickHistorySource _source = new();
    private readonly QueueDispatcher _ui = new();
    private readonly BarViewModel _bar;
    private readonly FrequencyHistoryViewModel _vm;

    public FrequencyHistoryViewModelTests()
    {
        _bar = new BarViewModel(_feed, new ImmediateDispatcher(), new MemorySettings(), _time, NullLogger<BarViewModel>.Instance, new FakeAppWindows());
        _vm = new FrequencyHistoryViewModel(_bar, _feed, _source, _ui, _time, NullLogger<FrequencyHistoryViewModel>.Instance);
    }

    public void Dispose()
    {
        _vm.Dispose();
        _bar.Dispose();
    }

    /// <summary>A tick <paramref name="minutesAgo"/> minutes before now with last digit <paramref name="digit"/>.</summary>
    private static Tick TickOf(Symbol symbol, double minutesAgo, int digit) =>
        Tick.Create(symbol, Now.AddMinutes(-minutesAgo), 100m + digit / 100m);

    /// <summary>Completes the latest download and lets the "UI thread" apply it.</summary>
    private async Task Download(params Tick[] ticks)
    {
        _source.Latest.Result.SetResult(ticks);
        await Eventually.True(() => { _ui.RunAll(); return !_vm.IsLoading; }, "the download is applied");
    }

    [Fact]
    public void Opening_downloads_the_last_day_plus_the_lead_of_the_bars_symbol()
    {
        _vm.Start();

        var request = Assert.Single(_source.Requests);
        Assert.Equal("R_100", request.Symbol.Code);
        Assert.Equal(Now, request.To);
        Assert.Equal(Now - TimeSpan.FromDays(1) - FrequencyHistoryViewModel.LeadDownload, request.From);
        Assert.True(_vm.IsLoading);
        Assert.Null(_vm.History);
    }

    [Fact]
    public async Task Ticks_that_arrive_during_the_download_are_kept_and_later_ones_extend_the_chart()
    {
        _vm.Start();
        _feed.SendTick(TickOf(R100, 0.5, 7), Now);
        _ui.RunAll();

        await Download(TickOf(R100, 3, 1), TickOf(R100, 2, 2));

        Assert.NotNull(_vm.History);
        Assert.Equal(3, _vm.History.Ticks.Count);
        var changes = 0;
        _vm.Changed += (_, _) => changes++;

        _feed.SendTick(TickOf(R100, 0, 4), Now);
        _ui.RunAll();

        Assert.Equal(4, _vm.History.Ticks.Count);
        Assert.Equal(1, changes);
        Assert.Equal("25.0%", _vm.Legend[4].Latest);
    }

    [Fact]
    public async Task Changing_the_bars_timeline_length_recomputes_the_chart()
    {
        _vm.Start();
        await Download(TickOf(R100, 3, 1), TickOf(R100, 2, 1), TickOf(R100, 1, 2), TickOf(R100, 0, 3));
        Assert.Equal("50.0%", _vm.Legend[1].Latest);   // newest point over all 4 (fewer than 1000)
        var changes = 0;
        _vm.Changed += (_, _) => changes++;

        _bar.SelectedTimelineLength = 50;
        Assert.Equal(50, _vm.History!.Length);
        _bar.SelectedTimelineLength = 1000;

        Assert.Equal(1000, _vm.History.Length);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Selecting_a_digit_in_the_legend_selects_it_in_the_bar()
    {
        _vm.Start();
        await Download(TickOf(R100, 1, 1));

        _vm.SelectDigitCommand.Execute(6);

        Assert.Equal(6, _bar.SelectedDigit);
        Assert.Equal(6, _vm.SelectedDigit);
        Assert.True(_vm.Legend[6].IsSelected);
        Assert.False(_vm.Legend[0].IsSelected);
    }

    [Fact]
    public async Task Switching_the_symbol_downloads_the_new_one()
    {
        await _bar.StartAsync(CancellationToken.None);   // loads the symbol list
        _vm.Start();
        await Download(TickOf(R100, 1, 1));

        _bar.SelectedSymbol = _bar.Symbols.Single(s => s.Code == "R_10");

        Assert.Equal(2, _source.Requests.Count);
        Assert.Equal("R_10", _source.Latest.Symbol.Code);
        Assert.Null(_vm.History);
        Assert.True(_vm.IsLoading);
    }

    [Fact]
    public async Task A_failed_download_can_be_retried()
    {
        _vm.Start();
        _source.Latest.Result.SetException(new IOException("offline"));
        await Eventually.True(() => { _ui.RunAll(); return _vm.HasFailed; }, "the failure is shown");
        Assert.Contains("offline", _vm.Status);

        _vm.RetryCommand.Execute(null);   // the new download stays pending

        Assert.Equal(2, _source.Requests.Count);
        Assert.False(_vm.HasFailed);
        Assert.True(_vm.IsLoading);
    }

    [Fact]
    public void Closing_the_window_stops_the_download_and_the_live_updates()
    {
        _vm.Start();
        var first = _source.Latest;

        _vm.Dispose();

        Assert.True(first.Token.IsCancellationRequested);
        _feed.SendTick(TickOf(R100, 0, 4), Now);
        Assert.Equal(0, _ui.Pending);   // no longer subscribed to the feed
        Assert.Null(_vm.History);
    }
}
