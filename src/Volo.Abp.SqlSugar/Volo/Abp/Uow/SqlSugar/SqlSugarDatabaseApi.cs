using Volo.Abp.SqlSugar;

namespace Volo.Abp.Uow.SqlSugar;

/// <summary>
/// Represents a SqlSugar database session in a unit of work.
/// This API intentionally does not implement <see cref="ISupportsSavingChanges"/>
/// because SqlSugar executes write operations immediately.
/// </summary>
public class SqlSugarDatabaseApi : IDatabaseApi
{
    /// <summary>
    /// Gets the logical ABP SqlSugar database context.
    /// </summary>
    public IAbpSqlSugarDbContext DbContext { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarDatabaseApi"/> class.
    /// </summary>
    public SqlSugarDatabaseApi(IAbpSqlSugarDbContext dbContext)
    {
        DbContext = dbContext;
    }
}
