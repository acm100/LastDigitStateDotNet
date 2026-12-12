using System.Globalization;
using Microsoft.Extensions.Logging;

namespace LastDigit.Presentation.Logging;

/// <summary>One log line, as shown in the log window and written to the log file.</summary>
/// <param name="Sequence">Increasing number, unique per run; lets readers skip entries they already hold.</param>
public sealed record LogEntry(long Sequence, DateTimeOffset Time, LogLevel Level, string Category, string Message, string? Exception)
{
    /// <summary>Last segment of the category, e.g. "DerivTickFeed".</summary>
    public string Source { get; } = Category[(Category.LastIndexOf('.') + 1)..];

    public string LevelText => LevelName(Level);

    public string TimeText => Time.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    /// <summary>The message, followed by the exception (if any) on the next lines.</summary>
    public string Text => Exception is null ? Message : $"{Message}{Environment.NewLine}{Exception}";

    /// <summary>The single-entry text used by the file and by "Copy".</summary>
    public string Format() =>
        string.Create(CultureInfo.InvariantCulture,
            $"{Time.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff zzz} {LevelText} {Source}: {Text}");

    public static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "---",
    };
}
