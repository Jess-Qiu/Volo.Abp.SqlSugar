using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Linq;

namespace Volo.Abp.SqlSugar.Linq;

/// <summary>
/// Executes whitelisted <see cref="SqlSugarQueryable{T}"/> queries through SqlSugar's native asynchronous API.
/// </summary>
public class SqlSugarAsyncQueryableProvider : IAsyncQueryableProvider, ISingletonDependency
{
    /// <inheritdoc />
    public virtual bool CanExecute<T>(IQueryable<T> queryable)
    {
        return queryable.Provider is SqlSugarQueryProvider;
    }

    /// <inheritdoc />
    public virtual Task<bool> ContainsAsync<T>(
        IQueryable<T> queryable,
        T item,
        CancellationToken cancellationToken = default
    )
    {
        // There is no safe, general SQL translation for arbitrary CLR EqualityComparer semantics.
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.Contains));
    }

    /// <inheritdoc />
    public virtual Task<bool> AnyAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).AnyAsync(cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<bool> AnyAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).AnyAsync(predicate, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<bool> AllAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return AllCore(queryable, predicate, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<int> CountAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).CountAsync(cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<int> CountAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).CountAsync(predicate, cancellationToken);
    }

    /// <inheritdoc />
    public virtual async Task<long> LongCountAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return await Build(queryable).CountAsync(cancellationToken);
    }

    /// <inheritdoc />
    public virtual async Task<long> LongCountAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return await Build(queryable).CountAsync(predicate, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<T> FirstAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return FirstCore(queryable, null, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<T> FirstAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return FirstCore(queryable, predicate, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<T?> FirstOrDefaultAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return FirstOrDefaultCore(queryable, null, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<T?> FirstOrDefaultAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return FirstOrDefaultCore(queryable, predicate, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<T> LastAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.Last));
    }

    /// <inheritdoc />
    public virtual Task<T> LastAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.Last));
    }

    /// <inheritdoc />
    public virtual Task<T?> LastOrDefaultAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.LastOrDefault));
    }

    /// <inheritdoc />
    public virtual Task<T?> LastOrDefaultAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.LastOrDefault));
    }

    /// <inheritdoc />
    public virtual Task<T> SingleAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, null, false, cancellationToken)!;
    }

    /// <inheritdoc />
    public virtual Task<T> SingleAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, predicate, false, cancellationToken)!;
    }

    /// <inheritdoc />
    public virtual Task<T?> SingleOrDefaultAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, null, true, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<T?> SingleOrDefaultAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, predicate, true, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<T> MinAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return AggregateCore<T, T>(
            queryable,
            Identity<T>(),
            nameof(Queryable.Min),
            cancellationToken
        );
    }

    /// <inheritdoc />
    public virtual Task<TResult> MinAsync<T, TResult>(
        IQueryable<T> queryable,
        Expression<Func<T, TResult>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AggregateCore<T, TResult>(
            queryable,
            selector,
            nameof(Queryable.Min),
            cancellationToken
        );
    }

    /// <inheritdoc />
    public virtual Task<T> MaxAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return AggregateCore<T, T>(
            queryable,
            Identity<T>(),
            nameof(Queryable.Max),
            cancellationToken
        );
    }

    /// <inheritdoc />
    public virtual Task<TResult> MaxAsync<T, TResult>(
        IQueryable<T> queryable,
        Expression<Func<T, TResult>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AggregateCore<T, TResult>(
            queryable,
            selector,
            nameof(Queryable.Max),
            cancellationToken
        );
    }

    /// <inheritdoc />
    public virtual Task<decimal> SumAsync(
        IQueryable<decimal> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<decimal, decimal>(source, Identity<decimal>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<decimal?> SumAsync(
        IQueryable<decimal?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<decimal?, decimal?>(source, Identity<decimal?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<decimal> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, decimal>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<decimal?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, decimal?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<int> SumAsync(
        IQueryable<int> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<int, int>(source, Identity<int>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<int?> SumAsync(
        IQueryable<int?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<int?, int?>(source, Identity<int?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<int> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, int>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<int?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, int?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<long> SumAsync(
        IQueryable<long> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<long, long>(source, Identity<long>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<long?> SumAsync(
        IQueryable<long?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<long?, long?>(source, Identity<long?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<long> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, long>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<long?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, long?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> SumAsync(
        IQueryable<double> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<double, double>(source, Identity<double>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> SumAsync(
        IQueryable<double?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<double?, double?>(source, Identity<double?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float> SumAsync(
        IQueryable<float> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<float, float>(source, Identity<float>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float?> SumAsync(
        IQueryable<float?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<float?, float?>(source, Identity<float?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, float>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, float?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<decimal> AverageAsync(
        IQueryable<decimal> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<decimal, decimal>(source, Identity<decimal>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<decimal?> AverageAsync(
        IQueryable<decimal?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<decimal?, decimal?>(source, Identity<decimal?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<decimal> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, decimal>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<decimal?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, decimal?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> AverageAsync(
        IQueryable<int> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<int, double>(source, Identity<int>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> AverageAsync(
        IQueryable<int?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<int?, double?>(source, Identity<int?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> AverageAsync(
        IQueryable<long> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<long, double>(source, Identity<long>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> AverageAsync(
        IQueryable<long?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<long?, double?>(source, Identity<long?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> AverageAsync(
        IQueryable<double> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<double, double>(source, Identity<double>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> AverageAsync(
        IQueryable<double?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<double?, double?>(source, Identity<double?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<double?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float> AverageAsync(
        IQueryable<float> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<float, float>(source, Identity<float>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float?> AverageAsync(
        IQueryable<float?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<float?, float?>(source, Identity<float?>(), cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, float>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual Task<float?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, float?>(queryable, selector, cancellationToken);
    }

    /// <inheritdoc />
    public virtual async Task<List<T>> ToListAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        var result = await Build(queryable).ToListAsync(cancellationToken);
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    /// <inheritdoc />
    public virtual async Task<T[]> ToArrayAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToListAsync(queryable, cancellationToken)).ToArray();
    }

    private static SqlSugarQueryProvider Provider<T>(IQueryable<T> queryable)
    {
        return queryable.Provider as SqlSugarQueryProvider
            ?? throw new ArgumentException(
                "The queryable is not owned by SqlSugarQueryProvider.",
                nameof(queryable)
            );
    }

    private static ISugarQueryable<T> Build<T>(IQueryable<T> queryable)
    {
        if (queryable is not SqlSugarQueryable<T> sugarQueryable)
        {
            throw new ArgumentException(
                "The queryable is not a SqlSugarQueryable<T>.",
                nameof(queryable)
            );
        }

        return Provider(queryable).BuildSugarQuery(sugarQueryable.Pipeline);
    }

    private static async Task<bool> AllCore<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken
    )
    {
        var negated = Expression.Lambda<Func<T, bool>>(
            Expression.Not(predicate.Body),
            predicate.Parameters
        );
        return !await Build(queryable).AnyAsync(negated, cancellationToken);
    }

    private static async Task<T> FirstCore<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>>? predicate,
        CancellationToken cancellationToken
    )
    {
        var query = Build(queryable);
        if (predicate != null)
        {
            query = query.Where(predicate);
        }

        var result = (await query.Take(1).ToListAsync(cancellationToken)).First();
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    private static async Task<T?> FirstOrDefaultCore<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>>? predicate,
        CancellationToken cancellationToken
    )
    {
        var query = Build(queryable);
        if (predicate != null)
        {
            query = query.Where(predicate);
        }

        var result = (await query.Take(1).ToListAsync(cancellationToken)).FirstOrDefault();
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    private static async Task<T?> SingleCore<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>>? predicate,
        bool orDefault,
        CancellationToken cancellationToken
    )
    {
        var query = Build(queryable);
        if (predicate != null)
        {
            query = query.Where(predicate);
        }

        var items = await query.Take(2).ToListAsync(cancellationToken);
        var result = orDefault ? items.SingleOrDefault() : items.Single();
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    private static Task<TResult> SumCore<T, TResult>(
        IQueryable<T> queryable,
        LambdaExpression selector,
        CancellationToken cancellationToken
    )
    {
        return AggregateCore<T, TResult>(
            queryable,
            selector,
            nameof(Queryable.Sum),
            cancellationToken
        );
    }

    private static Task<TResult> AverageCore<T, TResult>(
        IQueryable<T> queryable,
        LambdaExpression selector,
        CancellationToken cancellationToken
    )
    {
        return AggregateCore<T, TResult>(
            queryable,
            selector,
            nameof(Queryable.Average),
            cancellationToken
        );
    }

    private static Task<TResult> AggregateCore<T, TResult>(
        IQueryable<T> queryable,
        LambdaExpression selector,
        string operation,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (
            selector.Body == selector.Parameters[0]
            && queryable is SqlSugarQueryable<T> sugarQueryable
        )
        {
            var provider = Provider(queryable);
            if (
                provider.TryBuildProjectedAggregateQuery(
                    sugarQueryable.Pipeline,
                    operation,
                    out var sourcePipeline,
                    out var projectedSelector
                )
            )
            {
                return SqlSugarTerminalExecutor.ExecuteAggregateAsync<TResult>(
                    provider.BuildSugarQuery(sourcePipeline),
                    sourcePipeline.ElementType,
                    operation,
                    projectedSelector,
                    cancellationToken
                );
            }
        }

        var typedSelector = ConvertResult<T, TResult>(selector);
        return operation switch
        {
            nameof(Queryable.Min) => Build(queryable).MinAsync(typedSelector),
            nameof(Queryable.Max) => Build(queryable).MaxAsync(typedSelector, cancellationToken),
            nameof(Queryable.Sum) => Build(queryable).SumAsync(typedSelector),
            nameof(Queryable.Average) => Build(queryable).AvgAsync(typedSelector),
            _ => throw SqlSugarQueryProvider.Unsupported(operation),
        };
    }

    private static Expression<Func<T, T>> Identity<T>()
    {
        var parameter = Expression.Parameter(typeof(T), "x");
        return Expression.Lambda<Func<T, T>>(parameter, parameter);
    }

    private static Expression<Func<T, TResult>> ConvertResult<T, TResult>(LambdaExpression selector)
    {
        var body =
            selector.Body.Type == typeof(TResult)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(TResult));
        return Expression.Lambda<Func<T, TResult>>(body, selector.Parameters);
    }
}
