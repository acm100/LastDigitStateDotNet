using System.Text;

namespace LastDigit.Presentation.Logging;

/// <summary>
/// Appends log lines to <c>lastdigit.log</c> in <see cref="Directory"/>. When the file passes
/// <see cref="MaxBytes"/> it becomes <c>lastdigit.1.log</c> (older ones shift up) and a new file starts;
/// at most <see cref="KeepFiles"/> old files are kept. Thread-safe. File problems never reach the app:
/// they turn file logging off for the rest of the run.
/// </summary>
public sealed class RollingLogFile : IDisposable
{
    public const string BaseName = "lastdigit";

    private readonly Lock _gate = new();
    private StreamWriter? _writer;
    private bool _failed;

    public RollingLogFile(string directory, long maxBytes = 1_000_000, int keepFiles = 5)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(keepFiles, 0);
        Directory = directory;
        MaxBytes = maxBytes;
        KeepFiles = keepFiles;
    }

    public string Directory { get; }

    public long MaxBytes { get; }

    public int KeepFiles { get; }

    public string CurrentPath => PathOf(0);

    /// <summary>Where logs go by default: the user's local application data, LastDigit/logs.</summary>
    public static string DefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastDigit", "logs");

    public void Write(LogEntry entry)
    {
        lock (_gate)
        {
            if (_failed)
                return;
            try
            {
                _writer ??= Open();
                if (_writer.BaseStream.Length >= MaxBytes)
                {
                    Roll();
                    _writer = Open();
                }
                _writer.WriteLine(entry.Format());
                _writer.Flush();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _failed = true;
                _writer?.Dispose();
                _writer = null;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private StreamWriter Open()
    {
        System.IO.Directory.CreateDirectory(Directory);
        var stream = new FileStream(CurrentPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        return new StreamWriter(stream, new UTF8Encoding(false));
    }

    private void Roll()
    {
        _writer!.Dispose();
        _writer = null;
        if (KeepFiles == 0)
        {
            File.Delete(CurrentPath);
            return;
        }
        File.Delete(PathOf(KeepFiles));
        for (var i = KeepFiles - 1; i >= 0; i--)
        {
            if (File.Exists(PathOf(i)))
                File.Move(PathOf(i), PathOf(i + 1));
        }
    }

    private string PathOf(int index) =>
        Path.Combine(Directory, index == 0 ? $"{BaseName}.log" : $"{BaseName}.{index}.log");
}
