using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Guids;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar;
using Volo.Abp.SqlSugar.DependencyInjection;
using Volo.Abp.SqlSugar.Linq;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// 基于 SqlSugar 实现的 ABP 仓储基类；写操作立即执行 SQL，事务提交与回滚由外层工作单元（UOW）统一管理。
/// </summary>
/// <typeparam name="TDbContext">仓储使用的 ABP SqlSugar DbContext 类型。</typeparam>
/// <typeparam name="TEntity">仓储操作的实体类型。</typeparam>
public class SqlSugarRepository<TDbContext, TEntity>
    : RepositoryBase<TEntity>,
        ISqlSugarRepository<TEntity>
    where TDbContext : class, IAbpSqlSugarDbContext
    where TEntity : class, IEntity
{
    // 动态排序字段白名单正则：仅允许标识符加可选 ASC/DESC，阻止注入任意 SQL 片段。
    private const string SortingSegmentPattern = @"^[A-Za-z_][A-Za-z0-9_]*(\s+(asc|desc))?$";

    private readonly Lazy<AbpSqlSugarEntityOptions<TEntity>> _entityOptionsLazy;

    /// <summary>
    /// 获取当前工作单元的 SqlSugar DbContext 提供程序。
    /// </summary>
    protected ISqlSugarDbContextProvider<TDbContext> DbContextProvider { get; }

    /// <summary>
    /// 获取当前实体的 SqlSugar 仓储配置。
    /// </summary>
    /// <value>当前实体生效的配置实例；未显式配置时返回空配置 <c>Empty</c>。</value>
    protected virtual AbpSqlSugarEntityOptions<TEntity> EntityOptions => _entityOptionsLazy.Value;

    /// <summary>
    /// 获取 ABP 审计属性设置器，用于写入创建、修改、删除与版本审计字段。
    /// </summary>
    public virtual IAuditPropertySetter AuditPropertySetter =>
        LazyServiceProvider.LazyGetRequiredService<IAuditPropertySetter>();

    /// <summary>
    /// 获取用于客户端生成 GUID 主键的 GUID 生成器。
    /// </summary>
    public virtual IGuidGenerator GuidGenerator =>
        LazyServiceProvider.LazyGetService<IGuidGenerator>(SimpleGuidGenerator.Instance);

    /// <summary>
    /// 获取仓储数据过滤器，负责显式拼接软删除与多租户过滤条件。
    /// </summary>
    public virtual ISqlSugarRepositoryFilterer RepositoryFilterer =>
        LazyServiceProvider.LazyGetRequiredService<ISqlSugarRepositoryFilterer>();

    /// <summary>
    /// 获取实体变更与聚合根领域事件收集器。
    /// </summary>
    public virtual ISqlSugarDomainEventCollector DomainEventCollector =>
        LazyServiceProvider.LazyGetRequiredService<ISqlSugarDomainEventCollector>();

    /// <summary>
    /// 获取当前 UOW 共享的原始并发戳快照存储。
    /// </summary>
    public virtual SqlSugarConcurrencyStampSnapshot ConcurrencyStampSnapshot =>
        LazyServiceProvider.LazyGetRequiredService<SqlSugarConcurrencyStampSnapshot>();

    /// <summary>
    /// 初始化 <see cref="SqlSugarRepository{TDbContext,TEntity}" /> 类的新实例。
    /// </summary>
    /// <param name="dbContextProvider">当前工作单元的 DbContext 提供程序。</param>
    /// <param name="lazyServiceProvider">ABP 延迟服务提供程序，用于按需解析审计、过滤器与事件等服务。</param>
    public SqlSugarRepository(
        ISqlSugarDbContextProvider<TDbContext> dbContextProvider,
        IAbpLazyServiceProvider lazyServiceProvider
    )
        : base("SqlSugar")
    {
        DbContextProvider = dbContextProvider;
        LazyServiceProvider = lazyServiceProvider;
        // 延迟解析实体级配置，避免构造仓储时提前触发选项读取，并在未配置时回退到 Empty。
        _entityOptionsLazy = new Lazy<AbpSqlSugarEntityOptions<TEntity>>(() =>
            LazyServiceProvider
                .LazyGetRequiredService<IOptions<AbpSqlSugarOptions>>()
                .Value.GetOrNull<TEntity>()
            ?? AbpSqlSugarEntityOptions<TEntity>.Empty
        );
    }

    /// <inheritdoc />
    public virtual async Task<ISqlSugarClient> GetClientAsync()
    {
        return (await GetDbContextAsync()).Client;
    }

    /// <summary>
    /// 获取当前工作单元的 DbContext；非多租户实体强制在宿主上下文解析以路由到宿主库。
    /// </summary>
    /// <returns>异步任务，完成后返回当前 UOW 的 DbContext 实例。</returns>
    protected virtual Task<TDbContext> GetDbContextAsync()
    {
        // 非多租户实体不受当前租户切换影响，在空租户（宿主）作用域内获取 DbContext 以使用宿主连接。
        if (!EntityHelper.IsMultiTenant<TEntity>())
        {
            using (CurrentTenant.Change(null))
            {
                return DbContextProvider.GetDbContextAsync();
            }
        }

        return DbContextProvider.GetDbContextAsync();
    }

    /// <inheritdoc />
    public virtual async Task<ISugarQueryable<TEntity>> GetSugarQueryableAsync()
    {
        var client = await GetClientAsync();
        // 在构建查询处显式拼接软删除与多租户过滤器，不依赖 SqlSugar 全局 QueryFilter。
        return RepositoryFilterer.ApplyDataFilters(client.Queryable<TEntity>());
    }

    /// <summary>
    /// 获取已应用数据过滤器并适配为 ABP <see cref="IQueryable{TEntity}" /> 的查询对象。
    /// </summary>
    /// <returns>异步任务，完成后返回基于白名单 LINQ 转换的根查询对象。</returns>
    /// <exception cref="NotSupportedException">后续执行白名单之外的 LINQ 操作或访问不支持的成员时抛出。</exception>
    /// <remarks>底层使用 <c>SqlSugarQueryProvider</c> 将白名单 LINQ 转换为 SqlSugar 原生查询，并在物化时自动记录并发戳快照。</remarks>
    public override Task<IQueryable<TEntity>> GetQueryableAsync()
    {
        return CreateAdaptedQueryableAsync(query => query);
    }

    /// <inheritdoc />
    [Obsolete("Use GetQueryableAsync method.")]
    protected override IQueryable<TEntity> GetQueryable()
    {
        return GetQueryableAsync().GetAwaiter().GetResult();
    }

    /// <summary>
    /// 获取应用了实体默认导航属性加载配置的查询对象。
    /// </summary>
    /// <returns>异步任务，完成后返回包含默认详情加载（若已配置）的查询对象。</returns>
    public override Task<IQueryable<TEntity>> WithDetailsAsync()
    {
        var withDetails = EntityOptions.DefaultWithDetailsFunc;
        return withDetails == null
            ? GetQueryableAsync()
            : CreateAdaptedQueryableAsync(query => withDetails(query));
    }

    /// <summary>
    /// 获取按指定导航属性路径加载详情的查询对象。
    /// </summary>
    /// <param name="propertySelectors">要加载的导航属性选择器，仅支持简单属性路径且最多 5 级。</param>
    /// <returns>异步任务，完成后返回追加了指定导航加载的查询对象。</returns>
    /// <exception cref="NotSupportedException">选择器不是简单属性路径或导航层级超过 5 级时抛出。</exception>
    public override Task<IQueryable<TEntity>> WithDetailsAsync(
        params Expression<Func<TEntity, object>>[] propertySelectors
    )
    {
        return CreateAdaptedQueryableAsync(query => IncludeDetails(query, propertySelectors));
    }

    /// <summary>
    /// 插入单个实体，写入前自动补齐 GUID 主键、初始并发戳与创建审计字段，并登记实体创建事件。
    /// </summary>
    /// <param name="entity">要插入的实体。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，SQL 立即执行且由外层 UOW 统一提交事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回已插入的实体。</returns>
    public override async Task<TEntity> InsertAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        // 写入前依次处理 Guid 主键生成、空并发戳初始化与 CreationTime/CreatorId 创建审计字段。
        CheckAndSetId(entity);
        SetConcurrencyStampIfNull(entity);
        AuditPropertySetter.SetCreationProperties(entity);

        var client = await GetClientAsync();
        await ((dynamic)client).Insertable<TEntity>(entity).ExecuteCommandAsync(cancellationToken);

        // SQL 执行成功后立即收集创建事件，由 UOW 在事务提交前统一发布，避免回滚时发出幽灵事件。
        DomainEventCollector.OnCreated(entity);

        // autoSave 参数有意忽略：SQL 立即执行，事务提交与回滚统一由当前 UOW 控制。
        return entity;
    }

    /// <summary>
    /// 批量插入实体，按配置批大小分批执行 SQL 并逐个登记创建事件。
    /// </summary>
    /// <param name="entities">要插入的实体集合；为空集合时不执行任何操作。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示批量插入异步操作的 <c>Task</c>。</returns>
    /// <exception cref="AbpException">配置的 <c>BatchSize</c> 小于等于 0 时抛出。</exception>
    /// <remarks>事务所有权始终归属外层 UOW，autoSave 参数有意忽略。</remarks>
    public override async Task InsertManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        // 先物化为数组避免多次枚举延迟加载集合产生不一致结果，空集合直接短路返回。
        var entityArray = entities.ToArray();
        if (entityArray.Length == 0)
        {
            return;
        }

        cancellationToken = GetCancellationToken(cancellationToken);
        // 在任何 SQL 执行前统一完成所有实体的主键、并发戳与创建审计字段赋值。
        foreach (var entity in entityArray)
        {
            CheckAndSetId(entity);
            SetConcurrencyStampIfNull(entity);
            AuditPropertySetter.SetCreationProperties(entity);
        }

        var client = await GetClientAsync();
        // 按 BatchSize 分批插入以控制单条 SQL 参数规模，每批成功后再登记该批实体的创建事件。
        foreach (var batch in CreateBatches(entityArray))
        {
            await ((dynamic)client)
                .Insertable<TEntity>(batch)
                .ExecuteCommandAsync(cancellationToken);
            foreach (var entity in batch)
            {
                DomainEventCollector.OnCreated(entity);
            }
        }
    }

    /// <summary>
    /// 更新单个实体并执行乐观并发检查；若实体已标记软删除，同时写入删除审计字段。
    /// </summary>
    /// <param name="entity">要更新的实体。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回已更新的实体（并发戳已刷新为新值）。</returns>
    /// <exception cref="AbpDbConcurrencyException">影响行数为 0，实体已被其他事务并发修改或删除时抛出。</exception>
    public override async Task<TEntity> UpdateAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        // 写入前递增实体版本号并设置 LastModificationTime/LastModifierId 修改审计字段。
        AuditPropertySetter.IncrementEntityVersionProperty(entity);
        AuditPropertySetter.SetModificationProperties(entity);

        // 若本次更新将实体置为已软删除状态，补齐 DeletionTime/DeleterId，后续事件收集器会改发删除事件。
        if (entity is ISoftDelete softDelete && softDelete.IsDeleted)
        {
            AuditPropertySetter.SetDeletionProperties(entity);
        }

        var client = await GetClientAsync();
        var affected = await ConcurrencyAwareUpdate(client, entity, cancellationToken);
        CheckConcurrencyAffectedRows(entity, affected);

        // 并发检查通过后再触发更新事件（软删除实体由收集器内部转为删除事件）。
        DomainEventCollector.OnUpdated(entity);

        // autoSave 参数有意忽略：事务所有权仍归属外层 UOW。
        return entity;
    }

    /// <summary>
    /// 批量更新实体，逐实体执行带各自原始并发戳的更新与事件收集。
    /// </summary>
    /// <param name="entities">要更新的实体集合。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示批量更新异步操作的 <c>Task</c>。</returns>
    /// <exception cref="AbpDbConcurrencyException">任一实体更新影响行数为 0 时抛出。</exception>
    /// <exception cref="AbpException">配置的 <c>BatchSize</c> 小于等于 0 时抛出。</exception>
    public override async Task UpdateManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        var entityArray = entities.ToArray();
        cancellationToken = GetCancellationToken(cancellationToken);

        foreach (var batch in CreateBatches(entityArray))
        {
            // 每个实体必须使用各自的原始并发戳，无法合并为单条 SQL；批次仅限制循环分组规模，原子性由 UOW 事务保证。
            foreach (var entity in batch)
            {
                await UpdateAsync(entity, false, cancellationToken);
            }
        }
    }

    /// <summary>
    /// 删除实体：实现软删除且未被标记硬删除的实体转为逻辑更新，否则执行物理删除。
    /// </summary>
    /// <param name="entity">要删除的实体。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示删除异步操作的 <c>Task</c>。</returns>
    /// <exception cref="AbpDbConcurrencyException">软删除更新影响行数为 0，实体已被并发修改或删除时抛出。</exception>
    /// <remarks>事务所有权始终归属外层 UOW，autoSave 参数有意忽略。</remarks>
    public override async Task DeleteAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var client = await GetClientAsync();

        // 软删除分支：未在当前 UOW 显式登记硬删除时，将 DELETE 转为 UPDATE 以保留数据。
        if (entity is ISoftDelete softDelete && !IsHardDeleted(entity))
        {
            // 设置 DeletionTime/DeleterId 删除审计字段并兜底将 IsDeleted 置为 true，随后走并发戳更新。
            AuditPropertySetter.SetDeletionProperties(entity);
            ObjectHelper.TrySetProperty(softDelete, x => x.IsDeleted, () => true);

            var affected = await ConcurrencyAwareUpdate(client, entity, cancellationToken);
            CheckConcurrencyAffectedRows(entity, affected);
        }
        else
        {
            // 非软删除实体或已显式硬删除的实体执行物理 DELETE。
            await ((dynamic)client)
                .Deleteable<TEntity>(entity)
                .ExecuteCommandAsync(cancellationToken);
        }

        // 物理删除与软删除均触发删除事件，不使用 IsDeleted 状态区分以免软删除实体漏发删除事件。
        DomainEventCollector.OnDeleted(entity);
    }

    /// <summary>
    /// 批量删除实体，按批逐个复用单实体删除逻辑以保持软删除、并发与事件语义一致。
    /// </summary>
    /// <param name="entities">要删除的实体集合。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示批量删除异步操作的 <c>Task</c>。</returns>
    /// <exception cref="AbpDbConcurrencyException">任一软删除实体更新影响行数为 0 时抛出。</exception>
    public override async Task DeleteManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        var entityArray = entities.ToArray();
        cancellationToken = GetCancellationToken(cancellationToken);

        foreach (var batch in CreateBatches(entityArray))
        {
            // 逐实体调用 DeleteAsync，确保软删除转换、删除审计字段、并发校验与删除事件逐一执行。
            foreach (var entity in batch)
            {
                await DeleteAsync(entity, false, cancellationToken);
            }
        }
    }

    /// <summary>
    /// 按条件删除匹配实体：先查出实体再逐个执行标准删除流程，保留软删除与事件语义。
    /// </summary>
    /// <param name="predicate">筛选待删除实体的表达式条件。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示条件删除异步操作的 <c>Task</c>。</returns>
    /// <exception cref="AbpDbConcurrencyException">任一软删除实体更新影响行数为 0 时抛出。</exception>
    public override async Task DeleteAsync(
        Expression<Func<TEntity, bool>> predicate,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        // 使用带软删除与租户过滤器的查询定位实体并记录并发戳快照，避免原生批量删除绕过仓储语义。
        var entities = await (await GetSugarQueryableAsync())
            .Where(predicate)
            .ToListAsync(cancellationToken);
        RememberEntities(entities);

        await DeleteManyAsync(entities, autoSave, cancellationToken);
    }

    /// <summary>
    /// 按条件直接执行物理 DELETE（逃生舱方法），不转软删除，也不写审计字段、校验并发戳或触发事件。
    /// </summary>
    /// <param name="predicate">筛选待物理删除记录的原生 SQL 转换条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示直接删除异步操作的 <c>Task</c>。</returns>
    /// <remarks>仅 SQL 执行纳入当前 UOW 事务；调用方需自行承担绕过软删除、审计与领域事件的后果。</remarks>
    public override async Task DeleteDirectAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var client = await GetClientAsync();

        // 有意执行物理删除：明确绕过软删除转换、审计字段、并发戳检查以及实体变更/聚合根领域事件。
        await ((dynamic)client)
            .Deleteable<TEntity>()
            .Where(predicate)
            .ExecuteCommandAsync(cancellationToken);
    }

    /// <summary>
    /// 获取全部实体列表（已应用数据过滤器）。
    /// </summary>
    /// <param name="includeDetails">是否加载默认配置的导航详情。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回实体列表；无匹配记录时返回空列表。</returns>
    public override async Task<List<TEntity>> GetListAsync(
        bool includeDetails = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var query = includeDetails
            ? await GetSugarQueryableWithDetailsAsync()
            : await GetSugarQueryableAsync();
        var entities = await query.ToListAsync(cancellationToken);
        // 记录物化时的并发戳快照，供同一 UOW 内后续更新或删除使用。
        RememberEntities(entities);
        return entities;
    }

    /// <summary>
    /// 按条件获取实体列表（已应用数据过滤器）。
    /// </summary>
    /// <param name="predicate">筛选实体的表达式条件。</param>
    /// <param name="includeDetails">是否加载默认配置的导航详情。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回符合条件的实体列表；无匹配时返回空列表。</returns>
    public override async Task<List<TEntity>> GetListAsync(
        Expression<Func<TEntity, bool>> predicate,
        bool includeDetails = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var query = includeDetails
            ? await GetSugarQueryableWithDetailsAsync()
            : await GetSugarQueryableAsync();
        var entities = await query.Where(predicate).ToListAsync(cancellationToken);
        RememberEntities(entities);
        return entities;
    }

    /// <inheritdoc />
    public override async Task<long> GetCountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        return await (await GetSugarQueryableAsync()).CountAsync(cancellationToken);
    }

    /// <summary>
    /// 获取分页实体列表，支持经过安全校验的动态排序字符串。
    /// </summary>
    /// <param name="skipCount">跳过的记录数。</param>
    /// <param name="maxResultCount">本次最多返回的记录数。</param>
    /// <param name="sorting">排序表达式，如 <c>Name asc, Id desc</c>；仅允许属性标识符与可选方向关键字，为空时不排序。</param>
    /// <param name="includeDetails">是否加载默认配置的导航详情。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回当前页的实体列表。</returns>
    /// <exception cref="ArgumentException">排序表达式包含非法标识符或非 ASC/DESC 片段时抛出。</exception>
    public override async Task<List<TEntity>> GetPagedListAsync(
        int skipCount,
        int maxResultCount,
        string sorting,
        bool includeDetails = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var query = includeDetails
            ? await GetSugarQueryableWithDetailsAsync()
            : await GetSugarQueryableAsync();

        if (!string.IsNullOrWhiteSpace(sorting))
        {
            // 动态 OrderBy 字符串存在注入风险，必须先经白名单正则校验与规范化后再拼接。
            query = query.OrderBy(ValidateSorting(sorting));
        }

        var entities = await query
            .Skip(skipCount)
            .Take(maxResultCount)
            .ToListAsync(cancellationToken);
        RememberEntities(entities);
        return entities;
    }

    /// <summary>
    /// 按条件查找单个实体（已应用数据过滤器），要求匹配结果唯一。
    /// </summary>
    /// <param name="predicate">筛选实体的表达式条件。</param>
    /// <param name="includeDetails">是否加载默认配置的导航详情，默认加载。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回匹配的实体；不存在时返回 <c>null</c>。</returns>
    /// <exception cref="InvalidOperationException">匹配条件命中多于一条实体时抛出。</exception>
    public override async Task<TEntity?> FindAsync(
        Expression<Func<TEntity, bool>> predicate,
        bool includeDetails = true,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var query = includeDetails
            ? await GetSugarQueryableWithDetailsAsync()
            : await GetSugarQueryableAsync();
        // 最多取 2 条即可判断唯一性，避免拉取全部匹配行，同时保留 SingleOrDefault 的多结果异常语义。
        var items = await query.Where(predicate).Take(2).ToListAsync(cancellationToken);
        var entity = items.SingleOrDefault();
        RememberEntity(entity);
        return entity;
    }

    /// <summary>
    /// 空实现的保存检查点：SqlSugar 仓储无变更追踪器，SQL 已在各写方法中立即执行。
    /// </summary>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示已完成操作的 <c>Task</c>。</returns>
    protected override Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // SqlSugar 没有 ChangeTracker 与 SaveChanges 检查点，事务一致性完全由外层 UOW 提交/回滚保证。
        return Task.CompletedTask;
    }

    /// <summary>
    /// 执行实体更新；实现 <see cref="IHasConcurrencyStamp" /> 时按原始并发戳限定 UPDATE 条件并生成新并发戳。
    /// </summary>
    /// <param name="client">当前 UOW 的 SqlSugar 客户端。</param>
    /// <param name="entity">要更新的实体。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回受影响的数据库行数；返回 0 表示并发冲突或记录已不存在。</returns>
    protected virtual async Task<int> ConcurrencyAwareUpdate(
        ISqlSugarClient client,
        TEntity entity,
        CancellationToken cancellationToken
    )
    {
        // 不支持并发戳的实体直接更新，不附加并发条件也不改写并发戳属性。
        if (entity is not IHasConcurrencyStamp stamped)
        {
            return await ((dynamic)client)
                .Updateable<TEntity>(entity)
                .ExecuteCommandAsync(cancellationToken);
        }

        // 取出物化时的原始并发戳用于 WHERE 比较，同时生成新并发戳赋给实体（会随 Updateable 一起写入数据库并覆盖实例属性）。
        var originalStamp = ConcurrencyStampSnapshot.TakeOrCurrent(entity);
        stamped.ConcurrencyStamp = Guid.NewGuid().ToString("N");

        // 不同数据库下 Updateable 默认主键条件与 Where 的组合行为可能不同；显式表达式同时包含全部主键与旧并发戳，
        // 确保即使外层覆盖 Where 也不会扩大更新范围。旧并发戳不匹配时影响行数为 0，由调用方抛出并发异常。
        return await ((dynamic)client)
            .Updateable<TEntity>(entity)
            .Where(BuildKeyAndStampExpression(client, entity, originalStamp))
            .ExecuteCommandAsync(cancellationToken);
    }

    /// <summary>
    /// 构建包含全部已映射主键与原始并发戳相等条件的更新 WHERE 表达式。
    /// </summary>
    /// <param name="client">用于读取实体映射元数据的 SqlSugar 客户端。</param>
    /// <param name="entity">提供主键当前值的实体。</param>
    /// <param name="originalStamp">更新前数据库中应有的原始并发戳。</param>
    /// <returns>以实体类型参数为参数的 <c>e =&gt; 主键条件 &amp;&amp; 并发戳条件</c> 表达式树。</returns>
    /// <exception cref="AbpException">SqlSugar 元数据中未映射任何主键列时抛出。</exception>
    protected virtual Expression<Func<TEntity, bool>> BuildKeyAndStampExpression(
        ISqlSugarClient client,
        TEntity entity,
        string originalStamp
    )
    {
        var parameter = Expression.Parameter(typeof(TEntity), "e");
        Expression? body = null;
        var entityInfo = client.EntityMaintenance.GetEntityInfo<TEntity>();
        var primaryKeys = entityInfo.Columns.Where(column => column.IsPrimarykey).ToArray();

        if (primaryKeys.Length == 0)
        {
            throw new AbpException(
                $"No SqlSugar primary key is mapped for entity {typeof(TEntity).FullName}."
            );
        }

        // 支持联合主键：逐个拼接主键列相等条件并用逻辑与连接，防止漏判其他主键维度。
        foreach (var key in primaryKeys)
        {
            var property = Expression.Property(parameter, key.PropertyInfo);
            var value = key.PropertyInfo.GetValue(entity);
            var equality = Expression.Equal(property, Expression.Constant(value, property.Type));
            body = body == null ? equality : Expression.AndAlso(body, equality);
        }

        // 优先使用实体自身声明的 ConcurrencyStamp 属性，未显式声明时回退到接口成员访问（兼容显式接口实现）。
        var stampProperty = typeof(TEntity).GetProperty(
            nameof(IHasConcurrencyStamp.ConcurrencyStamp)
        );
        Expression stamp =
            stampProperty == null
                ? Expression.Property(
                    Expression.Convert(parameter, typeof(IHasConcurrencyStamp)),
                    nameof(IHasConcurrencyStamp.ConcurrencyStamp)
                )
                : Expression.Property(parameter, stampProperty);
        var stampEquality = Expression.Equal(
            stamp,
            Expression.Constant(originalStamp, typeof(string))
        );
        body = body == null ? stampEquality : Expression.AndAlso(body, stampEquality);

        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }

    /// <summary>
    /// 检查实体是否在当前 UOW 中被显式标记为物理删除（硬删除）。
    /// </summary>
    /// <param name="entity">要检查的实体。</param>
    /// <returns>当前 UOW 硬删除集合包含该实体时返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    protected virtual bool IsHardDeleted(TEntity entity)
    {
        var hardDeletedEntities =
            UnitOfWorkManager.Current?.Items.GetOrDefault(UnitOfWorkItemNames.HardDeletedEntities)
            as HashSet<IEntity>;
        return hardDeletedEntities?.Contains(entity) == true;
    }

    /// <summary>
    /// 为未赋值的 <c>Guid</c> 主键生成新值；数据库生成或自增列配置的实体跳过客户端赋值。
    /// </summary>
    /// <param name="entity">待检查并设置主键的实体。</param>
    protected virtual void CheckAndSetId(TEntity entity)
    {
        // 仅处理 IEntity<Guid> 且主键仍为默认值（全零）的实体，不覆盖调用方已指定的主键。
        if (entity is not IEntity<Guid> entityWithGuidId || entityWithGuidId.Id != default)
        {
            return;
        }

        var idProperty = entity.GetType().GetProperty("Id");
        var databaseGenerated = idProperty?.GetCustomAttribute<DatabaseGeneratedAttribute>();
        // 标注 DatabaseGenerated（非 None）的主键交由数据库计算默认值或计算列，客户端不生成。
        if (
            databaseGenerated != null
            && databaseGenerated.DatabaseGeneratedOption != DatabaseGeneratedOption.None
        )
        {
            return;
        }

        // SqlSugar 自增标识列同样交由数据库生成。
        if (idProperty?.GetCustomAttribute<SugarColumn>()?.IsIdentity == true)
        {
            return;
        }

        EntityHelper.TrySetId(entityWithGuidId, () => GuidGenerator.Create(), true);
    }

    /// <summary>
    /// 当实体实现 <see cref="IHasConcurrencyStamp" /> 且并发戳为空时，生成初始并发戳。
    /// </summary>
    /// <param name="entity">待初始化的实体。</param>
    protected virtual void SetConcurrencyStampIfNull(TEntity entity)
    {
        if (
            entity is IHasConcurrencyStamp stamped
            && string.IsNullOrEmpty(stamped.ConcurrencyStamp)
        )
        {
            stamped.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        }
    }

    /// <summary>
    /// 批量记录已物化实体的原始并发戳快照，用于后续乐观并发检查。
    /// </summary>
    /// <param name="entities">已物化的实体集合。</param>
    protected virtual void RememberEntities(IEnumerable<TEntity> entities)
    {
        foreach (var entity in entities)
        {
            ConcurrencyStampSnapshot.Remember(entity);
        }
    }

    /// <summary>
    /// 记录单个已物化实体的原始并发戳快照；实体为 <c>null</c> 时忽略。
    /// </summary>
    /// <param name="entity">已物化的实体，可为 <c>null</c>。</param>
    protected virtual void RememberEntity(TEntity? entity)
    {
        if (entity != null)
        {
            ConcurrencyStampSnapshot.Remember(entity);
        }
    }

    /// <summary>
    /// 按实体配置的 <c>BatchSize</c> 将数组切分为连续批次。
    /// </summary>
    /// <typeparam name="TItem">批次中的元素类型。</typeparam>
    /// <param name="items">待切分的完整数组。</param>
    /// <returns>按顺序产出的子数组序列；空输入数组不产出任何批次。</returns>
    /// <exception cref="AbpException">配置的 <c>BatchSize</c> 小于等于 0 时抛出。</exception>
    protected virtual IEnumerable<TItem[]> CreateBatches<TItem>(TItem[] items)
    {
        var batchSize = EntityOptions.BatchSize;
        // 提前拦截非法步长，防止循环步进为 0 或负数导致死循环或数组越界。
        if (batchSize <= 0)
        {
            throw new AbpException(
                $"{nameof(AbpSqlSugarEntityOptions<TEntity>.BatchSize)} must be greater than zero."
            );
        }

        for (var offset = 0; offset < items.Length; offset += batchSize)
        {
            var count = Math.Min(batchSize, items.Length - offset);
            var batch = new TItem[count];
            Array.Copy(items, offset, batch, 0, count);
            yield return batch;
        }
    }

    /// <summary>
    /// 校验并规范化动态排序表达式，拒绝属性标识符与排序方向之外的字符。
    /// </summary>
    /// <param name="sorting">原始排序字符串，可包含逗号分隔的多个排序段。</param>
    /// <returns>逐段去除首尾空白并以 <c>, </c> 重新连接后的规范化排序字符串。</returns>
    /// <exception cref="ArgumentException">任一排序段不匹配白名单正则时抛出。</exception>
    protected virtual string ValidateSorting(string sorting)
    {
        // 按逗号拆分多字段排序后逐段校验，确保不会混入括号、分号、注释符等 SQL 注入片段。
        var segments = sorting.Split(',');
        var normalized = new string[segments.Length];

        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index].Trim();
            if (
                !Regex.IsMatch(
                    segment,
                    SortingSegmentPattern,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
                )
            )
            {
                throw new ArgumentException(
                    $"Invalid sorting segment '{segments[index]}'. Only property identifiers and optional ASC/DESC are allowed.",
                    nameof(sorting)
                );
            }

            normalized[index] = segment;
        }

        return string.Join(", ", normalized);
    }

    /// <summary>
    /// 获取已应用数据过滤器及默认导航加载配置的原生 SqlSugar 查询。
    /// </summary>
    /// <returns>异步任务，完成后返回包含默认详情加载的原生查询对象。</returns>
    protected virtual async Task<ISugarQueryable<TEntity>> GetSugarQueryableWithDetailsAsync()
    {
        var query = await GetSugarQueryableAsync();
        return EntityOptions.DefaultWithDetailsFunc?.Invoke(query) ?? query;
    }

    /// <summary>
    /// 基于已应用数据过滤器的原生查询创建白名单 LINQ 适配器根查询。
    /// </summary>
    /// <param name="configure">在过滤后根查询上追加导航加载等原生配置的委托。</param>
    /// <returns>包装 SqlSugar 查询的 <see cref="IQueryable{TEntity}" />。</returns>
    /// <exception cref="NotSupportedException">枚举查询时执行白名单外的 LINQ 方法或不支持的成员访问时抛出。</exception>
    private async Task<IQueryable<TEntity>> CreateAdaptedQueryableAsync(
        Func<ISugarQueryable<TEntity>, ISugarQueryable<TEntity>> configure
    )
    {
        var client = await GetClientAsync();
        // 工厂委托保证每次枚举根查询都重新获取过滤后的原生查询，避免复用有状态的 ISugarQueryable；同时注入并发戳快照以记录物化实体。
        var provider = SqlSugarQueryProvider.Create(
            () => configure(RepositoryFilterer.ApplyDataFilters(client.Queryable<TEntity>())),
            ConcurrencyStampSnapshot
        );
        return provider.CreateRootQuery<TEntity>();
    }

    /// <summary>
    /// 将导航属性选择器转换为 SqlSugar 字符串路径的 Includes 调用。
    /// </summary>
    /// <param name="query">原生 SqlSugar 查询。</param>
    /// <param name="propertySelectors">导航属性路径选择器集合。</param>
    /// <returns>追加了指定导航加载的原生查询对象。</returns>
    /// <exception cref="NotSupportedException">导航路径不是简单属性路径或超过 5 级时抛出。</exception>
    private static ISugarQueryable<TEntity> IncludeDetails(
        ISugarQueryable<TEntity> query,
        IEnumerable<Expression<Func<TEntity, object>>> propertySelectors
    )
    {
        foreach (var selector in propertySelectors)
        {
            var path = GetMemberPath(selector);
            var parts = path.Split('.');
            // IncludesByNameString 仅提供 1 至 5 级重载，超出层级时提示改用 GetSugarQueryableAsync 配合原生 Includes。
            query = parts.Length switch
            {
                1 => query.IncludesByNameString(parts[0]),
                2 => query.IncludesByNameString(parts[0], parts[1]),
                3 => query.IncludesByNameString(parts[0], parts[1], parts[2]),
                4 => query.IncludesByNameString(parts[0], parts[1], parts[2], parts[3]),
                5 => query.IncludesByNameString(parts[0], parts[1], parts[2], parts[3], parts[4]),
                _ => throw new NotSupportedException(
                    $"Navigation path '{path}' exceeds SqlSugar's five-level IncludesByNameString overload. "
                        + "Use GetSugarQueryableAsync() and native Includes for deeper paths."
                ),
            };
        }

        return query;
    }

    /// <summary>
    /// 从 Lambda 表达式中提取以点分隔的简单成员访问路径（如 <c>A.B.Name</c>）。
    /// </summary>
    /// <param name="selector">导航属性选择器 Lambda 表达式。</param>
    /// <returns>从外层到内层排列的成员名称路径字符串。</returns>
    /// <exception cref="NotSupportedException">表达式不是以 Lambda 参数为根的直接属性链时抛出。</exception>
    private static string GetMemberPath(LambdaExpression selector)
    {
        Expression expression = selector.Body;
        // 剥离 object 类型装箱等隐式转换节点，还原真实的成员访问表达式。
        while (
            expression is UnaryExpression unary
            && (
                unary.NodeType == ExpressionType.Convert
                || unary.NodeType == ExpressionType.ConvertChecked
            )
        )
        {
            expression = unary.Operand;
        }

        // 自叶向根收集成员名入栈，使后续出栈顺序即为从实体根属性到叶子属性的路径顺序。
        var members = new Stack<string>();
        while (expression is MemberExpression member)
        {
            members.Push(member.Member.Name);
            expression = member.Expression!;
        }

        // 剥完成员后必须恰好回到 Lambda 参数本身，以排除方法调用、常量或跨对象表达式。
        if (expression != selector.Parameters[0] || members.Count == 0)
        {
            throw new NotSupportedException(
                $"Navigation selector '{selector}' must be a simple property path."
            );
        }

        return string.Join(".", members);
    }

    /// <summary>
    /// 校验更新或软删除的影响行数，为 0 时抛出乐观并发异常。
    /// </summary>
    /// <param name="entity">参与更新或软删除的实体。</param>
    /// <param name="affected">数据库实际影响的行数。</param>
    /// <exception cref="AbpDbConcurrencyException">影响行数为 0，说明记录已被其他事务并发修改或删除时抛出。</exception>
    private static void CheckConcurrencyAffectedRows(TEntity entity, int affected)
    {
        if (affected != 0)
        {
            return;
        }

        // WHERE 中的主键或旧并发戳未命中记录，说明并发戳已过期，交由 UOW 捕获并回滚事务。
        throw new AbpDbConcurrencyException(
            $"The entity {typeof(TEntity).Name}({string.Join(",", entity.GetKeys())}) was updated or deleted by another transaction."
        );
    }
}

/// <summary>
/// 基于 SqlSugar 实现的 ABP 单主键仓储，提供按主键查询与删除的便捷方法。
/// </summary>
/// <typeparam name="TDbContext">仓储使用的 ABP SqlSugar DbContext 类型。</typeparam>
/// <typeparam name="TEntity">仓储操作的实体类型，必须实现 <see cref="IEntity{TKey}" />。</typeparam>
/// <typeparam name="TKey">实体主键类型。</typeparam>
public class SqlSugarRepository<TDbContext, TEntity, TKey>
    : SqlSugarRepository<TDbContext, TEntity>,
        ISqlSugarRepository<TEntity, TKey>
    where TDbContext : class, IAbpSqlSugarDbContext
    where TEntity : class, IEntity<TKey>
{
    /// <summary>
    /// 初始化 <see cref="SqlSugarRepository{TDbContext,TEntity,TKey}" /> 类的新实例。
    /// </summary>
    /// <param name="dbContextProvider">当前工作单元的 DbContext 提供程序。</param>
    /// <param name="lazyServiceProvider">ABP 延迟服务提供程序。</param>
    public SqlSugarRepository(
        ISqlSugarDbContextProvider<TDbContext> dbContextProvider,
        IAbpLazyServiceProvider lazyServiceProvider
    )
        : base(dbContextProvider, lazyServiceProvider) { }

    /// <summary>
    /// 根据主键获取实体；若实体不存在（或被数据过滤器过滤）则抛出异常。
    /// </summary>
    /// <param name="id">实体主键值。</param>
    /// <param name="includeDetails">是否加载默认配置的导航详情，默认加载。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回匹配的实体。</returns>
    /// <exception cref="EntityNotFoundException{TEntity}">指定主键的实体不存在或已被软删除/租户过滤器排除时抛出。</exception>
    public virtual async Task<TEntity> GetAsync(
        TKey id,
        bool includeDetails = true,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await FindAsync(id, includeDetails, cancellationToken);
        if (entity == null)
        {
            throw new EntityNotFoundException<TEntity>(id);
        }

        return entity;
    }

    /// <summary>
    /// 根据主键查找实体，默认应用数据过滤器并可加载导航详情。
    /// </summary>
    /// <param name="id">实体主键值。</param>
    /// <param name="includeDetails">是否加载默认配置的导航详情，默认加载。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回匹配的实体；不存在时返回 <c>null</c>。</returns>
    public virtual async Task<TEntity?> FindAsync(
        TKey id,
        bool includeDetails = true,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var query = includeDetails
            ? await GetSugarQueryableWithDetailsAsync()
            : await GetSugarQueryableAsync();
        // 主键具有唯一性，Take(1) 限制最多读取一行，并记录并发戳快照供后续写操作使用。
        var items = await query
            .Where(EntityHelper.CreateEqualityExpressionForId<TEntity, TKey>(id))
            .Take(1)
            .ToListAsync(cancellationToken);
        var entity = items.FirstOrDefault();
        RememberEntity(entity);
        return entity;
    }

    /// <summary>
    /// 按主键删除实体；先按 ID 查找（不加载详情导航），实体不存在时静默返回。
    /// </summary>
    /// <param name="id">要删除实体的主键值。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示按主键删除异步操作的 <c>Task</c>。</returns>
    public virtual async Task DeleteAsync(
        TKey id,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await FindAsync(id, false, cancellationToken);
        // 已被软删除或租户过滤器排除的记录视为不存在，避免重复触发删除审计与事件。
        if (entity != null)
        {
            await DeleteAsync(entity, autoSave, cancellationToken);
        }
    }

    /// <summary>
    /// 按主键集合批量删除实体，按批查询存在的实体后执行标准删除流程。
    /// </summary>
    /// <param name="ids">要删除实体的主键集合。</param>
    /// <param name="autoSave">是否立即保存；SqlSugar 仓储忽略该参数，由外层 UOW 控制事务。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示按主键集合删除异步操作的 <c>Task</c>。</returns>
    /// <exception cref="AbpDbConcurrencyException">软删除更新影响行数为 0 时抛出。</exception>
    public virtual async Task DeleteManyAsync(
        IEnumerable<TKey> ids,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        // 按批通过 IN 条件一次查出存在的实体并记录并发戳，避免逐 ID 查询造成 N+1 问题，同时复用基类删除逻辑。
        foreach (var batch in CreateBatches(ids.ToArray()))
        {
            var entities = await (await GetSugarQueryableAsync())
                .Where(entity => batch.Contains(entity.Id))
                .ToListAsync(cancellationToken);
            RememberEntities(entities);
            await base.DeleteManyAsync(entities, autoSave, cancellationToken);
        }
    }
}
