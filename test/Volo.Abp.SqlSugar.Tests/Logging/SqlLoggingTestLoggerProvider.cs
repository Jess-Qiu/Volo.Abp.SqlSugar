using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace Volo.Abp.SqlSugar.Logging;

/// <summary>
/// 测试用内存日志提供器，用于断言日志级别、结构化字段、异常与脱敏结果。
/// </summary>
internal sealed class SqlLoggingTestLoggerProvider : ILoggerProvider
{
    private readonly List<CapturedSqlLog> _logs = new();
    private readonly object _sync = new();

    public IReadOnlyList<CapturedSqlLog> GetLogs()
    {
        lock (_sync)
        {
            return _logs.ToList();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _logs.Clear();
        }
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new CapturingLogger(this, categoryName);
    }

    public void Dispose() { }

    private void Add(CapturedSqlLog entry)
    {
        lock (_sync)
        {
            _logs.Add(entry);
        }
    }

    private sealed class CapturingLogger : ILogger
    {
        private readonly SqlLoggingTestLoggerProvider _owner;
        private readonly string _categoryName;

        public CapturingLogger(SqlLoggingTestLoggerProvider owner, string categoryName)
        {
            _owner = owner;
            _categoryName = categoryName;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            var values = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    values[pair.Key] = pair.Value;
                }
            }

            _owner.Add(
                new CapturedSqlLog
                {
                    CategoryName = _categoryName,
                    LogLevel = logLevel,
                    Message = formatter(state, exception),
                    Exception = exception,
                    Properties = values,
                }
            );
        }
    }
}

internal sealed class CapturedSqlLog
{
    public string CategoryName { get; init; } = string.Empty;

    public LogLevel LogLevel { get; init; }

    public string Message { get; init; } = string.Empty;

    public Exception? Exception { get; init; }

    public Dictionary<string, object?> Properties { get; init; } = new();

    public string ExecutionId =>
        Properties.TryGetValue("ExecutionId", out var value)
            ? value?.ToString() ?? string.Empty
            : string.Empty;

    public double ElapsedMs =>
        Properties.TryGetValue("ElapsedMs", out var value)
            ? Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)
            : -1;
}
