using System.Threading.Tasks;
using SqlSugar;

namespace Volo.Abp.SqlSugar.Clients;

/// <summary>
/// 负责根据创建上下文构造 <see cref="SqlSugarClient"/>：
/// 新建独立连接，或复用 UOW 中已有的连接与事务（共享事务参与方）。
/// </summary>
public interface IAbpSqlSugarClientFactory
{
    /// <summary>
    /// 根据创建上下文为指定的逻辑数据库上下文创建并配置 SqlSugar 客户端。
    /// </summary>
    /// <param name="creationContext">包含连接串、配置标识及可选共享连接/事务的创建上下文。</param>
    /// <param name="dbContext">提供数据库类型与连接配置钩子的逻辑数据库上下文。</param>
    /// <returns>异步任务，完成后返回已配置的 SqlSugar 客户端。</returns>
    Task<SqlSugarClient> CreateAsync(
        SqlSugarDbContextCreationContext creationContext,
        IAbpSqlSugarDbContext dbContext
    );
}
