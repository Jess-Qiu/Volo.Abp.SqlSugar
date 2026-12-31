using System.Threading.Tasks;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 仓储通过它获取当前工作单元中的逻辑数据库上下文。
/// 默认实现为 <see cref="Volo.Abp.Uow.SqlSugar.UnitOfWorkSqlSugarDbContextProvider{TDbContext}"/>。
/// </summary>
/// <typeparam name="TDbContext">逻辑数据库上下文类型。</typeparam>
public interface ISqlSugarDbContextProvider<TDbContext>
    where TDbContext : class, IAbpSqlSugarDbContext
{
    /// <summary>
    /// 获取当前工作单元中的逻辑数据库上下文。
    /// </summary>
    /// <returns>异步任务，完成后返回已绑定当前工作单元连接与事务的数据库上下文。</returns>
    /// <remarks>必须在单位工作（UOW）范围内调用，返回的上下文仅在当前 UOW 内有效。</remarks>
    Task<TDbContext> GetDbContextAsync();
}
