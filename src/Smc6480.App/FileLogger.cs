using System.Text;

namespace Smc6480.App;

internal sealed class FileLogger
{
    private readonly object _sync = new();
    private readonly string _logDirectory;

    public FileLogger(string baseDirectory)
    {
        _logDirectory = Path.Combine(baseDirectory, "logs");
    }

    public string Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        lock (_sync)
        {
            Directory.CreateDirectory(_logDirectory);
            var path = Path.Combine(_logDirectory, $"{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
        }

        return line;
    }
}
