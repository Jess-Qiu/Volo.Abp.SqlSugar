using Microsoft.Extensions.Logging;

namespace Volo.Abp.SqlSugar.Logging;

/// <summary>
/// SqlSugar AOP SQL 日志选项；仅通过代码配置，不绑定 <c>appsettings.json</c> 配置节。
/// </summary>
public class AbpSqlSugarSqlLoggingOptions
{
    /// <summary>
    /// 是否启用 SQL 日志输出；默认 <c>false</c>。
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// SQL 执行前日志的输出级别；默认 <see cref="LogLevel.Debug" />。
    /// </summary>
    public LogLevel ExecutingLogLevel { get; set; } = LogLevel.Debug;

    /// <summary>
    /// SQL 执行完成日志的输出级别；默认 <see cref="LogLevel.Information" />。
    /// </summary>
    public LogLevel ExecutedLogLevel { get; set; } = LogLevel.Information;

    /// <summary>
    /// SQL 执行出错日志的输出级别；默认 <see cref="LogLevel.Error" />。
    /// </summary>
    public LogLevel ErrorLogLevel { get; set; } = LogLevel.Error;
}
