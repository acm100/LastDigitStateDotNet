using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LastDigit.Presentation.Logging;

namespace LastDigit.Presentation;

/// <summary>
/// The log window: the last <see cref="LogBook.Capacity"/> entries of this run, updated live,
/// plus copying them all and opening the folder that holds the log files.
/// </summary>
public sealed partial class LogViewModel : ObservableObject, IDisposable
{
    private readonly LogBook _book;
    private readonly IUiDispatcher _ui;
    private readonly IClipboardService _clipboard;
    private readonly IFolderOpener _folders;
    private long _lastSequence;   // UI thread

    public LogViewModel(LogBook book, RollingLogFile file, IUiDispatcher ui, IClipboardService clipboard, IFolderOpener folders)
    {
        _book = book;
        _ui = ui;
        _clipboard = clipboard;
        _folders = folders;
        LogFolder = file.Directory;

        // Subscribe first, then load: an entry added in between arrives twice and is skipped by its sequence.
        _book.Added += OnAdded;
        foreach (var entry in _book.Snapshot())
            Append(entry);
    }

    /// <summary>Oldest first.</summary>
    public ObservableCollection<LogEntry> Entries { get; } = [];

    public string LogFolder { get; }

    /// <summary>Short confirmation after a button press, e.g. "Copied 120 entries".</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    [RelayCommand]
    private async Task CopyAsync()
    {
        var text = string.Join(Environment.NewLine, Entries.Select(e => e.Format()));
        try
        {
            await _clipboard.SetTextAsync(text);
            Notice = Entries.Count == 1 ? "Copied 1 entry" : $"Copied {Entries.Count} entries";
        }
        catch (Exception ex)
        {
            Notice = $"Copy failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        try
        {
            _folders.Open(LogFolder);
            Notice = "";
        }
        catch (Exception ex)
        {
            Notice = $"Cannot open {LogFolder}: {ex.Message}";
        }
    }

    public void Dispose() => _book.Added -= OnAdded;

    private void OnAdded(object? sender, LogEntry entry) => _ui.Post(() => Append(entry));

    private void Append(LogEntry entry)
    {
        if (entry.Sequence <= _lastSequence)
            return;
        _lastSequence = entry.Sequence;
        if (Entries.Count == _book.Capacity)
            Entries.RemoveAt(0);
        Entries.Add(entry);
    }
}
