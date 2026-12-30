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
/// An ABP repository implemented with SqlSugar.
/// </summary>
public class SqlSugarRepository<TDbContext, TEntity>
    : RepositoryBase<TEntity>,
        ISqlSugarRepository<TEntity>
    where TDbContext : class, IAbpSqlSugarDbContext
    where TEntity : class, IEntity
{
    private const string SortingSegmentPattern = @"^[A-Za-z_][A-Za-z0-9_]*(\s+(asc|desc))?$";

    private readonly Lazy<AbpSqlSugarEntityOptions<TEntity>> _entityOptionsLazy;

    /// <summary>
    /// Gets the current unit-of-work DbContext provider.
    /// </summary>
    protected ISqlSugarDbContextProvider<TDbContext> DbContextProvider { get; }

    /// <summary>
    /// Gets entity-specific SqlSugar options.
    /// </summary>
    protected virtual AbpSqlSugarEntityOptions<TEntity> EntityOptions => _entityOptionsLazy.Value;

    /// <summary>
    /// Gets the ABP audit property setter.
    /// </summary>
    public virtual IAuditPropertySetter AuditPropertySetter =>
        LazyServiceProvider.LazyGetRequiredService<IAuditPropertySetter>();

    /// <summary>
    /// Gets the GUID generator used for client-generated keys.
    /// </summary>
    public virtual IGuidGenerator GuidGenerator =>
        LazyServiceProvider.LazyGetService<IGuidGenerator>(SimpleGuidGenerator.Instance);

    /// <summary>
    /// Gets the repository data filterer.
    /// </summary>
    public virtual ISqlSugarRepositoryFilterer RepositoryFilterer =>
        LazyServiceProvider.LazyGetRequiredService<ISqlSugarRepositoryFilterer>();

    /// <summary>
    /// Gets the entity and domain event collector.
    /// </summary>
    public virtual ISqlSugarDomainEventCollector DomainEventCollector =>
        LazyServiceProvider.LazyGetRequiredService<ISqlSugarDomainEventCollector>();

    /// <summary>
    /// Gets the unit-of-work concurrency stamp snapshot store.
    /// </summary>
    public virtual SqlSugarConcurrencyStampSnapshot ConcurrencyStampSnapshot =>
        LazyServiceProvider.LazyGetRequiredService<SqlSugarConcurrencyStampSnapshot>();

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarRepository{TDbContext,TEntity}"/> class.
    /// </summary>
    public SqlSugarRepository(
        ISqlSugarDbContextProvider<TDbContext> dbContextProvider,
        IAbpLazyServiceProvider lazyServiceProvider
    )
        : base("SqlSugar")
    {
        DbContextProvider = dbContextProvider;
        LazyServiceProvider = lazyServiceProvider;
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
    /// Gets the current unit-of-work DbContext, forcing host routing for non-multi-tenant entities.
    /// </summary>
    protected virtual Task<TDbContext> GetDbContextAsync()
    {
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
        return RepositoryFilterer.ApplyDataFilters(client.Queryable<TEntity>());
    }

    /// <inheritdoc />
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

    /// <inheritdoc />
    public override Task<IQueryable<TEntity>> WithDetailsAsync()
    {
        var withDetails = EntityOptions.DefaultWithDetailsFunc;
        return withDetails == null
            ? GetQueryableAsync()
            : CreateAdaptedQueryableAsync(query => withDetails(query));
    }

    /// <inheritdoc />
    public override Task<IQueryable<TEntity>> WithDetailsAsync(
        params Expression<Func<TEntity, object>>[] propertySelectors
    )
    {
        return CreateAdaptedQueryableAsync(query => IncludeDetails(query, propertySelectors));
    }

    /// <inheritdoc />
    public override async Task<TEntity> InsertAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        CheckAndSetId(entity);
        SetConcurrencyStampIfNull(entity);
        AuditPropertySetter.SetCreationProperties(entity);

        var client = await GetClientAsync();
        await ((dynamic)client).Insertable<TEntity>(entity).ExecuteCommandAsync(cancellationToken);

        DomainEventCollector.OnCreated(entity);

        // autoSave is intentionally ignored: SQL executes immediately and the surrounding UOW commits the transaction.
        return entity;
    }

    /// <inheritdoc />
    public override async Task InsertManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        var entityArray = entities.ToArray();
        if (entityArray.Length == 0)
        {
            return;
        }

        cancellationToken = GetCancellationToken(cancellationToken);
        foreach (var entity in entityArray)
        {
            CheckAndSetId(entity);
            SetConcurrencyStampIfNull(entity);
            AuditPropertySetter.SetCreationProperties(entity);
        }

        var client = await GetClientAsync();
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

        // autoSave is intentionally ignored: transaction ownership remains with the UOW.
    }

    /// <inheritdoc />
    public override async Task<TEntity> UpdateAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        AuditPropertySetter.IncrementEntityVersionProperty(entity);
        AuditPropertySetter.SetModificationProperties(entity);

        if (entity is ISoftDelete softDelete && softDelete.IsDeleted)
        {
            AuditPropertySetter.SetDeletionProperties(entity);
        }

        var client = await GetClientAsync();
        var affected = await ConcurrencyAwareUpdate(client, entity, cancellationToken);
        CheckConcurrencyAffectedRows(entity, affected);

        DomainEventCollector.OnUpdated(entity);

        // autoSave is intentionally ignored: transaction ownership remains with the UOW.
        return entity;
    }

    /// <inheritdoc />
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
            // Each entity uses its own original stamp. Grouping is bounded by BatchSize and the UOW supplies atomicity.
            foreach (var entity in batch)
            {
                await UpdateAsync(entity, false, cancellationToken);
            }
        }
    }

    /// <inheritdoc />
    public override async Task DeleteAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var client = await GetClientAsync();

        if (entity is ISoftDelete softDelete && !IsHardDeleted(entity))
        {
            AuditPropertySetter.SetDeletionProperties(entity);
            ObjectHelper.TrySetProperty(softDelete, x => x.IsDeleted, () => true);

            var affected = await ConcurrencyAwareUpdate(client, entity, cancellationToken);
            CheckConcurrencyAffectedRows(entity, affected);
        }
        else
        {
            await ((dynamic)client)
                .Deleteable<TEntity>(entity)
                .ExecuteCommandAsync(cancellationToken);
        }

        DomainEventCollector.OnDeleted(entity);

        // autoSave is intentionally ignored: transaction ownership remains with the UOW.
    }

    /// <inheritdoc />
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
            foreach (var entity in batch)
            {
                await DeleteAsync(entity, false, cancellationToken);
            }
        }
    }

    /// <inheritdoc />
    public override async Task DeleteAsync(
        Expression<Func<TEntity, bool>> predicate,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var entities = await (await GetSugarQueryableAsync())
            .Where(predicate)
            .ToListAsync(cancellationToken);
        RememberEntities(entities);

        await DeleteManyAsync(entities, autoSave, cancellationToken);
    }

    /// <inheritdoc />
    public override async Task DeleteDirectAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
        var client = await GetClientAsync();

        // Deliberate physical DELETE: no soft-delete conversion, auditing, concurrency stamps, or events.
        await ((dynamic)client)
            .Deleteable<TEntity>()
            .Where(predicate)
            .ExecuteCommandAsync(cancellationToken);
    }

    /// <inheritdoc />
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
        RememberEntities(entities);
        return entities;
    }

    /// <inheritdoc />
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

    /// <inheritdoc />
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
            query = query.OrderBy(ValidateSorting(sorting));
        }

        var entities = await query
            .Skip(skipCount)
            .Take(maxResultCount)
            .ToListAsync(cancellationToken);
        RememberEntities(entities);
        return entities;
    }

    /// <inheritdoc />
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
        var items = await query.Where(predicate).Take(2).ToListAsync(cancellationToken);
        var entity = items.SingleOrDefault();
        RememberEntity(entity);
        return entity;
    }

    /// <inheritdoc />
    protected override Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // SqlSugar has no change tracker or SaveChanges checkpoint; repository SQL is already executed.
        return Task.CompletedTask;
    }

    /// <summary>
    /// Updates an entity and applies the original concurrency stamp when supported.
    /// </summary>
    protected virtual async Task<int> ConcurrencyAwareUpdate(
        ISqlSugarClient client,
        TEntity entity,
        CancellationToken cancellationToken
    )
    {
        if (entity is not IHasConcurrencyStamp stamped)
        {
            return await ((dynamic)client)
                .Updateable<TEntity>(entity)
                .ExecuteCommandAsync(cancellationToken);
        }

        var originalStamp = ConcurrencyStampSnapshot.TakeOrCurrent(entity);
        stamped.ConcurrencyStamp = Guid.NewGuid().ToString("N");

        // Where and Updateable's default primary-key condition can compose differently across databases.
        // Verify the generated SQL contains both predicates (docs/sqlsugar/05-auditing.md §5.2). The
        // explicit expression includes the key as well, so an overriding Where cannot widen the update.
        return await ((dynamic)client)
            .Updateable<TEntity>(entity)
            .Where(BuildKeyAndStampExpression(client, entity, originalStamp))
            .ExecuteCommandAsync(cancellationToken);
    }

    /// <summary>
    /// Builds a predicate containing every mapped primary key and the original concurrency stamp.
    /// </summary>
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

        foreach (var key in primaryKeys)
        {
            var property = Expression.Property(parameter, key.PropertyInfo);
            var value = key.PropertyInfo.GetValue(entity);
            var equality = Expression.Equal(property, Expression.Constant(value, property.Type));
            body = body == null ? equality : Expression.AndAlso(body, equality);
        }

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
    /// Returns whether the entity was explicitly marked for physical deletion in this UOW.
    /// </summary>
    protected virtual bool IsHardDeleted(TEntity entity)
    {
        var hardDeletedEntities =
            UnitOfWorkManager.Current?.Items.GetOrDefault(UnitOfWorkItemNames.HardDeletedEntities)
            as HashSet<IEntity>;
        return hardDeletedEntities?.Contains(entity) == true;
    }

    /// <summary>
    /// Generates a GUID key unless database generation is configured.
    /// </summary>
    protected virtual void CheckAndSetId(TEntity entity)
    {
        if (entity is not IEntity<Guid> entityWithGuidId || entityWithGuidId.Id != default)
        {
            return;
        }

        var idProperty = entity.GetType().GetProperty("Id");
        var databaseGenerated = idProperty?.GetCustomAttribute<DatabaseGeneratedAttribute>();
        if (
            databaseGenerated != null
            && databaseGenerated.DatabaseGeneratedOption != DatabaseGeneratedOption.None
        )
        {
            return;
        }

        if (idProperty?.GetCustomAttribute<SugarColumn>()?.IsIdentity == true)
        {
            return;
        }

        EntityHelper.TrySetId(entityWithGuidId, () => GuidGenerator.Create(), true);
    }

    /// <summary>
    /// Assigns an initial concurrency stamp when needed.
    /// </summary>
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
    /// Records materialized entities for optimistic concurrency checks.
    /// </summary>
    protected virtual void RememberEntities(IEnumerable<TEntity> entities)
    {
        foreach (var entity in entities)
        {
            ConcurrencyStampSnapshot.Remember(entity);
        }
    }

    /// <summary>
    /// Records a materialized entity for optimistic concurrency checks.
    /// </summary>
    protected virtual void RememberEntity(TEntity? entity)
    {
        if (entity != null)
        {
            ConcurrencyStampSnapshot.Remember(entity);
        }
    }

    /// <summary>
    /// Splits a batch according to the configured entity batch size.
    /// </summary>
    protected virtual IEnumerable<TItem[]> CreateBatches<TItem>(TItem[] items)
    {
        var batchSize = EntityOptions.BatchSize;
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
    /// Validates and normalizes a dynamic sorting expression.
    /// </summary>
    protected virtual string ValidateSorting(string sorting)
    {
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
    /// Gets a native query with configured default navigation loading.
    /// </summary>
    protected virtual async Task<ISugarQueryable<TEntity>> GetSugarQueryableWithDetailsAsync()
    {
        var query = await GetSugarQueryableAsync();
        return EntityOptions.DefaultWithDetailsFunc?.Invoke(query) ?? query;
    }

    private async Task<IQueryable<TEntity>> CreateAdaptedQueryableAsync(
        Func<ISugarQueryable<TEntity>, ISugarQueryable<TEntity>> configure
    )
    {
        var client = await GetClientAsync();
        var provider = SqlSugarQueryProvider.Create(
            () => configure(RepositoryFilterer.ApplyDataFilters(client.Queryable<TEntity>())),
            ConcurrencyStampSnapshot
        );
        return provider.CreateRootQuery<TEntity>();
    }

    private static ISugarQueryable<TEntity> IncludeDetails(
        ISugarQueryable<TEntity> query,
        IEnumerable<Expression<Func<TEntity, object>>> propertySelectors
    )
    {
        foreach (var selector in propertySelectors)
        {
            var path = GetMemberPath(selector);
            var parts = path.Split('.');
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

    private static string GetMemberPath(LambdaExpression selector)
    {
        Expression expression = selector.Body;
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

        var members = new Stack<string>();
        while (expression is MemberExpression member)
        {
            members.Push(member.Member.Name);
            expression = member.Expression!;
        }

        if (expression != selector.Parameters[0] || members.Count == 0)
        {
            throw new NotSupportedException(
                $"Navigation selector '{selector}' must be a simple property path."
            );
        }

        return string.Join(".", members);
    }

    private static void CheckConcurrencyAffectedRows(TEntity entity, int affected)
    {
        if (affected != 0)
        {
            return;
        }

        throw new AbpDbConcurrencyException(
            $"The entity {typeof(TEntity).Name}({string.Join(",", entity.GetKeys())}) was updated or deleted by another transaction."
        );
    }
}

/// <summary>
/// An ABP single-key repository implemented with SqlSugar.
/// </summary>
public class SqlSugarRepository<TDbContext, TEntity, TKey>
    : SqlSugarRepository<TDbContext, TEntity>,
        ISqlSugarRepository<TEntity, TKey>
    where TDbContext : class, IAbpSqlSugarDbContext
    where TEntity : class, IEntity<TKey>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarRepository{TDbContext,TEntity,TKey}"/> class.
    /// </summary>
    public SqlSugarRepository(
        ISqlSugarDbContextProvider<TDbContext> dbContextProvider,
        IAbpLazyServiceProvider lazyServiceProvider
    )
        : base(dbContextProvider, lazyServiceProvider) { }

    /// <inheritdoc />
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

    /// <inheritdoc />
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
        var items = await query
            .Where(EntityHelper.CreateEqualityExpressionForId<TEntity, TKey>(id))
            .Take(1)
            .ToListAsync(cancellationToken);
        var entity = items.FirstOrDefault();
        RememberEntity(entity);
        return entity;
    }

    /// <inheritdoc />
    public virtual async Task DeleteAsync(
        TKey id,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await FindAsync(id, false, cancellationToken);
        if (entity != null)
        {
            await DeleteAsync(entity, autoSave, cancellationToken);
        }
    }

    /// <inheritdoc />
    public virtual async Task DeleteManyAsync(
        IEnumerable<TKey> ids,
        bool autoSave = false,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken = GetCancellationToken(cancellationToken);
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
