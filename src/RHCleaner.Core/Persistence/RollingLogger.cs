using System.Text;
using RHCleaner.Core.Abstractions;

namespace RHCleaner.Core.Persistence;

/// <summary>
/// Thread-safe UTF-8 audit logger that rotates to a .old sibling file when exceeding maxBytes.
/// </summary>
public sealed class RollingLogger : ILogger
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _filePath;
    private readonly string _oldFilePath;
    private readonly long _maxBytes;
    private readonly object _sync = new();
    private StreamWriter? _writer;
    private bool _disposed;

    public RollingLogger(string filePath, long maxBytes = 2 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes), "maxBytes must be positive.");

        _filePath = filePath;
        _maxBytes = maxBytes;

        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var name = Path.GetFileNameWithoutExtension(_filePath);
        var ext = Path.GetExtension(_filePath);
        _oldFilePath = string.IsNullOrEmpty(dir)
            ? $"{name}.old{ext}"
            : Path.Combine(dir, $"{name}.old{ext}");

        _writer = OpenWriter(_filePath);
    }

    public string FilePath => _filePath;

    public void WriteLine(string message)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            RotateIfNeeded();
            _writer ??= OpenWriter(_filePath);

            var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            _writer.WriteLine($"{timestamp} | {message}");
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_filePath))
            return;

        _writer?.Flush();
        var length = new FileInfo(_filePath).Length;
        if (length <= _maxBytes)
            return;

        _writer?.Dispose();
        _writer = null;

        File.Move(_filePath, _oldFilePath, overwrite: true);
        _writer = OpenWriter(_filePath);
    }

    private static StreamWriter OpenWriter(string path)
    {
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        return new StreamWriter(stream, Utf8NoBom) { AutoFlush = true };
    }
}
