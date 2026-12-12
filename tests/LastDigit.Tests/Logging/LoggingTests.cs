using LastDigit.Presentation;
using LastDigit.Presentation.Logging;
using LastDigit.Tests.Presentation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace LastDigit.Tests.Logging;

public sealed class LoggingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lastdigit-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
    private long _sequence;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private LogEntry Entry(string message, LogLevel level = LogLevel.Information) =>
        new(++_sequence, _time.GetUtcNow(), level, "LastDigit.Deriv.DerivTickFeed", message, null);

    [Fact]
    public void Book_keeps_only_the_newest_entries()
    {
        var book = new LogBook(capacity: 3);
        for (var i = 1; i <= 5; i++)
            book.Add(Entry($"m{i}"));

        Assert.Equal(["m3", "m4", "m5"], book.Snapshot().Select(e => e.Message));
    }

    [Fact]
    public void Entry_formats_level_source_and_exception()
    {
        var entry = new LogEntry(1, _time.GetUtcNow(), LogLevel.Warning, "LastDigit.Deriv.DerivTickFeed", "Connection failed", "System.IO.IOException: boom");

        var line = entry.Format();

        Assert.Contains(" WRN DerivTickFeed: Connection failed", line);
        Assert.EndsWith(Environment.NewLine + "System.IO.IOException: boom", line);
    }

    [Fact]
    public void Provider_keeps_app_debug_but_only_framework_information_and_up()
    {
        var book = new LogBook();
        using var provider = new AppLoggerProvider(book, null, _time);

        provider.CreateLogger("LastDigit.Presentation.BarViewModel").LogDebug("app debug");
        provider.CreateLogger("Microsoft.Maui.Something").LogDebug("framework debug");
        provider.CreateLogger("Microsoft.Maui.Something").LogWarning("framework warning");

        Assert.Equal(["app debug", "framework warning"], book.Snapshot().Select(e => e.Message));
        Assert.Equal([1L, 2L], book.Snapshot().Select(e => e.Sequence));
    }

    [Fact]
    public void Provider_writes_to_the_file_too()
    {
        var file = new RollingLogFile(_dir);
        using (var provider = new AppLoggerProvider(new LogBook(), file, _time))
            provider.CreateLogger("LastDigit.X").LogError(new InvalidOperationException("bad"), "It failed");

        var text = ReadShared(file.CurrentPath);
        Assert.Contains("ERR X: It failed", text);
        Assert.Contains("System.InvalidOperationException: bad", text);
    }

    [Fact]
    public void File_rolls_over_and_keeps_a_limited_number_of_old_files()
    {
        using var file = new RollingLogFile(_dir, maxBytes: 200, keepFiles: 2);

        for (var i = 0; i < 40; i++)
            file.Write(Entry($"message number {i:D3} with some padding to fill the file"));

        var names = Directory.GetFiles(_dir).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(["lastdigit.1.log", "lastdigit.2.log", "lastdigit.log"], names);
        Assert.All(Directory.GetFiles(_dir), path => Assert.True(new FileInfo(path).Length < 400));
        Assert.Contains("message number 039", ReadShared(file.CurrentPath));
    }

    [Fact]
    public void File_appends_across_runs()
    {
        using (var first = new RollingLogFile(_dir))
            first.Write(Entry("first run"));
        using (var second = new RollingLogFile(_dir))
            second.Write(Entry("second run"));

        var lines = File.ReadAllLines(Path.Combine(_dir, "lastdigit.log"));
        Assert.Equal(2, lines.Length);
    }

    [Fact]
    public void View_model_loads_held_entries_then_follows_live_without_duplicates()
    {
        var book = new LogBook(capacity: 3);
        var ui = new QueueDispatcher();
        book.Add(Entry("old 1"));
        book.Add(Entry("old 2"));
        using var vm = NewViewModel(book, ui);

        book.Add(Entry("live 1"));
        book.Add(Entry("live 2"));
        Assert.Equal(["old 1", "old 2"], vm.Entries.Select(e => e.Message));

        ui.RunAll();
        Assert.Equal(["old 2", "live 1", "live 2"], vm.Entries.Select(e => e.Message));
    }

    [Fact]
    public void View_model_skips_an_entry_seen_in_both_the_snapshot_and_the_event()
    {
        var book = new LogBook();
        var ui = new QueueDispatcher();
        var entry = Entry("raced");
        book.Add(entry);
        using var vm = NewViewModel(book, ui);

        book.Add(entry);   // same sequence again, as if delivered by the event after the snapshot
        ui.RunAll();

        Assert.Single(vm.Entries);
    }

    [Fact]
    public async Task Copy_puts_all_entries_on_the_clipboard()
    {
        var book = new LogBook();
        book.Add(Entry("one"));
        book.Add(Entry("two", LogLevel.Warning));
        var clipboard = new FakeClipboard();
        using var vm = NewViewModel(book, new ImmediateDispatcher(), clipboard);

        await vm.CopyCommand.ExecuteAsync(null);

        var lines = clipboard.Text!.Split(Environment.NewLine);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("INF DerivTickFeed: one", lines[0]);
        Assert.EndsWith("WRN DerivTickFeed: two", lines[1]);
        Assert.Equal("Copied 2 entries", vm.Notice);
    }

    [Fact]
    public void Open_log_folder_opens_the_file_directory()
    {
        var folders = new FakeFolderOpener();
        using var vm = NewViewModel(new LogBook(), new ImmediateDispatcher(), folders: folders);

        vm.OpenLogFolderCommand.Execute(null);

        Assert.Equal([_dir], folders.Opened);
    }

    private LogViewModel NewViewModel(LogBook book, IUiDispatcher ui, FakeClipboard? clipboard = null, FakeFolderOpener? folders = null) =>
        new(book, new RollingLogFile(_dir), ui, clipboard ?? new FakeClipboard(), folders ?? new FakeFolderOpener());

    /// <summary>Reads a log file while it is still open for writing, as a log viewer would.</summary>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(stream).ReadToEnd();
    }
}
