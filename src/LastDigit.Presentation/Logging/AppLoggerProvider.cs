using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation.Logging;

/// <summary>
/// Sends every log message to the <see cref="LogBook"/> (log window) and the <see cref="RollingLogFile"/>.
/// The app's own categories are kept from Debug up; framework categories from Information up.
/// </summary>
public sealed class AppLoggerProvider : ILoggerProvider
{
    private const string AppCategoryPrefix = "LastDigit.";

    private readonly LogBook _book;
    private readonly RollingLogFile? _file;
    private readonly TimeProvider _time;
    private long _sequence;

    public AppLoggerProvider(LogBook book, RollingLogFile? file, TimeProvider time)
    {
        _book = book;
        _file = file;
        _time = time;
    }

    public ILogger CreateLogger(string categoryName) => new AppLogger(this, categoryName);

    public void Dispose() => _file?.Dispose();

    private static LogLevel MinimumFor(string category) =>
        category.StartsWith(AppCategoryPrefix, StringComparison.Ordinal) ? LogLevel.Debug : LogLevel.Information;

    private void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var entry = new LogEntry(
            Interlocked.Increment(ref _sequence), _time.GetLocalNow(), level, category, message, exception?.ToString());
        _file?.Write(entry);
        _book.Add(entry);
    }

    private sealed class AppLogger(AppLoggerProvider provider, string category) : ILogger
    {
        private readonly LogLevel _minimum = MinimumFor(category);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _minimum;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                provider.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}
