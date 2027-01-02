using SqlSugar;

namespace Volo.Abp.SqlSugar.Logging;

/// <summary>
/// 为 SqlSugar <see cref="ConnectionConfig" /> 安装 SQL 执行前、执行后与出错 AOP 日志回调。
/// </summary>
public interface IAbpSqlSugarSqlLoggingInstaller
{
    /// <summary>
    /// 向连接配置追加 SQL 日志回调；重复调用同一配置实例不会重复注册，也不会覆盖已有回调。
    /// </summary>
    /// <param name="config">目标 SqlSugar 连接配置。</param>
    void Install(ConnectionConfig config);
}
