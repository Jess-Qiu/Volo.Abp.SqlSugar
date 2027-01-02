using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SqlSugar;

namespace Volo.Abp.SqlSugar.Logging;

/// <summary>
/// 默认 SqlSugar SQL 日志 AOP 安装器，使用 Microsoft <see cref="ILogger" /> 输出带执行耗时与脱敏参数的日志。
/// </summary>
public class AbpSqlSugarSqlLoggingInstaller : IAbpSqlSugarSqlLoggingInstaller
{
    /// <summary>
    /// SQL 日志使用的固定 <see cref="ILogger" /> 类别名。
    /// </summary>
    public const string LoggerCategoryName = "Volo.Abp.SqlSugar.SqlLogging";

    // 固定截断与脱敏策略作为内置保护，避免大字段参数或批量 SQL 撑爆日志通道。
    private const int MaxParameterValueLength = 128;
    private const int MaxSqlLength = 2000;
    private const string MaskedValue = "***";

    private static readonly string[] SensitiveKeywords =
    {
        "password",
        "pwd",
        "secret",
        "token",
        "connectionstring",
        "accesskey",
        "privatekey",
        "credential",
    };

    private readonly ILogger _logger;
    private readonly IOptionsMonitor<AbpSqlSugarSqlLoggingOptions> _optionsMonitor;
    private readonly object _installSync = new();
    private readonly ConditionalWeakTable<ConnectionConfig, object> _installedConfigs = new();

    /// <summary>
    /// 初始化 <see cref="AbpSqlSugarSqlLoggingInstaller" /> 类的新实例。
    /// </summary>
    /// <param name="loggerFactory">日志工厂，用于创建固定类别名的日志记录器。</param>
    /// <param name="optionsMonitor">SQL 日志选项监视器。</param>
    public AbpSqlSugarSqlLoggingInstaller(
        ILoggerFactory loggerFactory,
        IOptionsMonitor<AbpSqlSugarSqlLoggingOptions> optionsMonitor
    )
    {
        _logger = loggerFactory.CreateLogger(LoggerCategoryName);
        _optionsMonitor = optionsMonitor;
    }

    /// <inheritdoc />
    public void Install(ConnectionConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.AopEvents ??= new AopEvents();

        lock (_installSync)
        {
            if (_installedConfigs.TryGetValue(config, out _))
            {
                return;
            }

            var pendingExecutions = new AsyncLocal<Stack<SqlExecutionContext>?>();
            var executionConfig = config;
            var aopEvents = config.AopEvents;

            // 使用 += 追加，保留宿主在 ConfigureConnection 或 OnClientCreated 中配置的自定义 AOP 回调。
            aopEvents.OnLogExecuting += (sql, parameters) =>
            {
                var options = _optionsMonitor.CurrentValue;
                if (!options.IsEnabled)
                {
                    return;
                }

                var context = new SqlExecutionContext
                {
                    ExecutionId = Guid.NewGuid().ToString("N")[..12],
                    Sql = sql,
                    FormattedParameters = FormatParameters(parameters),
                };
                context.Stopwatch.Start();
                PushScope(pendingExecutions, context);

                if (!_logger.IsEnabled(options.ExecutingLogLevel))
                {
                    return;
                }

                _logger.Log(
                    options.ExecutingLogLevel,
                    null,
                    "SqlSugar SQL executing [{ExecutionId}] DbType={DbType} ConfigId={ConfigId} Sql={Sql} Parameters={Parameters}",
                    context.ExecutionId,
                    executionConfig.DbType,
                    executionConfig.ConfigId,
                    Truncate(sql, MaxSqlLength),
                    context.FormattedParameters
                );
            };

            aopEvents.OnLogExecuted += (sql, parameters) =>
            {
                var options = _optionsMonitor.CurrentValue;
                if (!options.IsEnabled)
                {
                    return;
                }

                var context = PopScope(pendingExecutions);
                if (!_logger.IsEnabled(options.ExecutedLogLevel))
                {
                    return;
                }

                context ??= SqlExecutionContext.CreateUnpaired(sql);
                _logger.Log(
                    options.ExecutedLogLevel,
                    null,
                    "SqlSugar SQL executed [{ExecutionId}] DbType={DbType} ConfigId={ConfigId} ElapsedMs={ElapsedMs} Sql={Sql} Parameters={Parameters}",
                    context.ExecutionId,
                    executionConfig.DbType,
                    executionConfig.ConfigId,
                    context.GetElapsedMilliseconds(),
                    Truncate(string.IsNullOrEmpty(sql) ? context.Sql : sql, MaxSqlLength),
                    parameters != null ? FormatParameters(parameters) : context.FormattedParameters
                );
            };

            aopEvents.OnError += exception =>
            {
                var options = _optionsMonitor.CurrentValue;
                if (!options.IsEnabled)
                {
                    return;
                }

                var context = PopScope(pendingExecutions);
                if (!_logger.IsEnabled(options.ErrorLogLevel))
                {
                    return;
                }

                context ??= SqlExecutionContext.CreateUnpaired(exception.Sql);
                var errorSql = !string.IsNullOrEmpty(exception.Sql) ? exception.Sql : context.Sql;
                var errorParameters = ToSugarParameters(exception.Parametres);

                // 只记录错误诊断日志，原 SqlSugarException 仍由 SqlSugar 抛出，不做吞异常处理。
                _logger.Log(
                    options.ErrorLogLevel,
                    exception,
                    "SqlSugar SQL failed [{ExecutionId}] DbType={DbType} ConfigId={ConfigId} ElapsedMs={ElapsedMs} Sql={Sql} Parameters={Parameters}",
                    context.ExecutionId,
                    executionConfig.DbType,
                    executionConfig.ConfigId,
                    context.GetElapsedMilliseconds(),
                    Truncate(errorSql, MaxSqlLength),
                    errorParameters != null
                        ? FormatParameters(errorParameters)
                        : context.FormattedParameters
                );
            };

            _installedConfigs.Add(config, new object());
        }
    }

    private static void PushScope(
        AsyncLocal<Stack<SqlExecutionContext>?> pendingExecutions,
        SqlExecutionContext context
    )
    {
        var stack = pendingExecutions.Value;
        if (stack == null)
        {
            stack = new Stack<SqlExecutionContext>();
            pendingExecutions.Value = stack;
        }

        lock (stack)
        {
            stack.Push(context);
        }
    }

    private static SqlExecutionContext? PopScope(
        AsyncLocal<Stack<SqlExecutionContext>?> pendingExecutions
    )
    {
        var stack = pendingExecutions.Value;
        if (stack == null)
        {
            return null;
        }

        lock (stack)
        {
            return stack.Count > 0 ? stack.Pop() : null;
        }
    }

    private static SugarParameter[]? ToSugarParameters(object? parameters)
    {
        return parameters switch
        {
            SugarParameter[] array => array,
            IEnumerable<SugarParameter> enumerable => enumerable.ToArray(),
            _ => null,
        };
    }

    private static string FormatParameters(SugarParameter[]? parameters)
    {
        if (parameters == null || parameters.Length == 0)
        {
            return "-";
        }

        var items = new string[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            if (parameter == null)
            {
                items[i] = "<null-parameter>";
                continue;
            }

            var name = parameter.ParameterName ?? string.Empty;
            var valueText = IsSensitive(name)
                ? MaskedValue
                : Truncate(FormatValue(parameter.Value), MaxParameterValueLength);
            items[i] = $"{name}={valueText} ({parameter.DbType})";
        }

        return string.Join(", ", items);
    }

    private static bool IsSensitive(string parameterName)
    {
        foreach (var keyword in SensitiveKeywords)
        {
            if (parameterName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatValue(object? value)
    {
        if (value == null)
        {
            return "null";
        }

        if (value == DBNull.Value)
        {
            return "DBNull";
        }

        if (value is byte[] bytes)
        {
            return $"<{bytes.Length} bytes>";
        }

        try
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }
        catch (Exception)
        {
            return "<unprintable>";
        }
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value ?? string.Empty;
        }

        return value[..maxLength] + "...";
    }

    private sealed class SqlExecutionContext
    {
        public string ExecutionId { get; set; } = string.Empty;

        public string? Sql { get; set; }

        public string FormattedParameters { get; set; } = "-";

        public Stopwatch Stopwatch { get; } = new();

        public double GetElapsedMilliseconds()
        {
            return Math.Max(0, Stopwatch.Elapsed.TotalMilliseconds);
        }

        public static SqlExecutionContext CreateUnpaired(string? sql)
        {
            return new SqlExecutionContext
            {
                ExecutionId = Guid.NewGuid().ToString("N")[..12],
                Sql = sql,
            };
        }
    }
}
