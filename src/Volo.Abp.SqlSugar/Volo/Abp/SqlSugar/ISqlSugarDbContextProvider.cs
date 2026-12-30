using System.Threading.Tasks;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 仓储通过它获取当前工作单元中的逻辑数据库上下文。
/// 默认实现为 <see cref="Volo.Abp.Uow.SqlSugar.UnitOfWorkSqlSugarDbContextProvider{TDbContext}"/>。
/// </summary>
public interface ISqlSugarDbContextProvider<TDbContext>
    where TDbContext : class, IAbpSqlSugarDbContext
{
    Task<TDbContext> GetDbContextAsync();
}
