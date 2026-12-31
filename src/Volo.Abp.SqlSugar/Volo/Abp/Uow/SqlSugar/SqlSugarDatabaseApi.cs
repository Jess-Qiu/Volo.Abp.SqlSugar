using Volo.Abp.SqlSugar;

namespace Volo.Abp.Uow.SqlSugar;

/// <summary>
/// 表示工作单元中的一个 SqlSugar 数据库会话。
/// </summary>
/// <remarks>
/// 故意不实现 <see cref="ISupportsSavingChanges"/>：SqlSugar 的写操作在调用时即执行 SQL，
/// 不存在 EF Core 那样的 ChangeTracker 待提交变更；数据一致性由 UOW 事务的提交或回滚保证。
/// </remarks>
public class SqlSugarDatabaseApi : IDatabaseApi
{
    /// <summary>
    /// 获取该会话关联的逻辑 ABP SqlSugar 数据库上下文。
    /// </summary>
    public IAbpSqlSugarDbContext DbContext { get; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarDatabaseApi"/> 类的新实例。
    /// </summary>
    /// <param name="dbContext">关联的数据库上下文，由当前 UOW 负责其客户端生命周期。</param>
    public SqlSugarDatabaseApi(IAbpSqlSugarDbContext dbContext)
    {
        DbContext = dbContext;
    }
}
