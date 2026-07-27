using Microsoft.Extensions.Logging;

namespace camWebNet.Services;

public static class FileLoggerExtensions
{
    public static ILoggingBuilder AddFile(this ILoggingBuilder builder, string filePath, LogLevel minLevel = LogLevel.Information)
    {
        builder.AddProvider(new FileLoggerProvider(filePath, minLevel));
        return builder;
    }
}

public class FileLoggerProvider : ILoggerProvider
{
    private readonly string _filePath;
    private readonly LogLevel _minLevel;
    private readonly object _lock = new();

    public FileLoggerProvider(string filePath, LogLevel minLevel)
    {
        _filePath = filePath;
        _minLevel = minLevel;
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new FileLogger(_filePath, _minLevel, _lock);
    }

    public void Dispose() { }
}

public class FileLogger : ILogger
{
    private readonly string _filePath;
    private readonly LogLevel _minLevel;
    private readonly object _lock;

    public FileLogger(string filePath, LogLevel minLevel, object lockObj)
    {
        _filePath = filePath;
        _minLevel = minLevel;
        _lock = lockObj;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= _minLevel;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;
        var message = formatter(state, exception);
        if (exception != null)
            message += $"\nException: {exception}";

        lock (_lock)
        {
            File.AppendAllText(_filePath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {message}\n");
        }
    }
}
