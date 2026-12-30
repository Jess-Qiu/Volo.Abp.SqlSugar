using System.Threading.Tasks;
using SqlSugar;

namespace Volo.Abp.SqlSugar.Clients;

/// <summary>
/// 负责根据创建上下文构造 <see cref="SqlSugarClient"/>：
/// 新建独立连接，或复用 UOW 中已有的连接与事务（共享事务参与方）。
/// </summary>
public interface IAbpSqlSugarClientFactory
{
    Task<SqlSugarClient> CreateAsync(
        SqlSugarDbContextCreationContext creationContext,
        IAbpSqlSugarDbContext dbContext
    );
}
