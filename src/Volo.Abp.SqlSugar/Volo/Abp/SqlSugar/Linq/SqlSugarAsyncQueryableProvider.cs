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
/// 通过 SqlSugar 原生异步 API 执行白名单约束下的 <see cref="SqlSugarQueryable{T}"/> 查询。
/// </summary>
/// <remarks>本类为无实例状态的单例服务（实现 <see cref="IAsyncQueryableProvider"/> 与 <see cref="ISingletonDependency"/>），仅处理白名单内的查询形状，不支持的操作会显式抛出 <see cref="NotSupportedException"/>。</remarks>
public class SqlSugarAsyncQueryableProvider : IAsyncQueryableProvider, ISingletonDependency
{
    /// <summary>
    /// 判断当前提供程序是否支持执行指定的查询序列。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要检查提供程序类型的查询序列。</param>
    /// <returns>若 <paramref name="queryable"/> 由 <see cref="SqlSugarQueryProvider"/> 提供查询服务则返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    public virtual bool CanExecute<T>(IQueryable<T> queryable)
    {
        return queryable.Provider is SqlSugarQueryProvider;
    }

    /// <summary>
    /// 异步判断序列中是否包含指定元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="item">要在序列中查找的元素。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中是否包含指定元素。</returns>
    /// <exception cref="NotSupportedException">Contains 所依赖的任意 CLR 相等比较语义无法安全翻译为 SQL，不在 SqlSugar 白名单支持范围内，调用时抛出。</exception>
    public virtual Task<bool> ContainsAsync<T>(
        IQueryable<T> queryable,
        T item,
        CancellationToken cancellationToken = default
    )
    {
        // 任意 CLR 相等比较器语义无法安全地统一翻译为 SQL，因此不支持 Contains 操作。
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.Contains));
    }

    /// <summary>
    /// 异步判断序列中是否存在任意元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后若序列非空则返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<bool> AnyAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).AnyAsync(cancellationToken);
    }

    /// <summary>
    /// 异步判断序列中是否存在满足指定条件的元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后若存在满足条件的元素则返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<bool> AnyAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).AnyAsync(predicate, cancellationToken);
    }

    /// <summary>
    /// 异步判断序列中的所有元素是否都满足指定条件。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后若所有元素均满足条件或序列为空则返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<bool> AllAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return AllCore(queryable, predicate, cancellationToken);
    }

    /// <summary>
    /// 异步计算序列中的元素个数。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中的元素个数。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<int> CountAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).CountAsync(cancellationToken);
    }

    /// <summary>
    /// 异步计算满足条件的序列元素个数。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的元素个数。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<int> CountAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return Build(queryable).CountAsync(predicate, cancellationToken);
    }

    /// <summary>
    /// 异步计算序列中的元素个数（64 位整数）。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列的元素个数（64 位整数）。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual async Task<long> LongCountAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        // SqlSugar 的 CountAsync 返回 int，await 后利用隐式数值转换满足 64 位返回契约。
        return await Build(queryable).CountAsync(cancellationToken);
    }

    /// <summary>
    /// 异步计算满足条件的序列元素个数（64 位整数）。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的元素个数（64 位整数）。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual async Task<long> LongCountAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return await Build(queryable).CountAsync(predicate, cancellationToken);
    }

    /// <summary>
    /// 异步返回序列中的第一个元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中的第一个元素。</returns>
    /// <exception cref="InvalidOperationException">序列为空时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T> FirstAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return FirstCore(queryable, null, cancellationToken);
    }

    /// <summary>
    /// 异步返回序列中满足条件的第一个元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的第一个元素。</returns>
    /// <exception cref="InvalidOperationException">没有满足条件的元素时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T> FirstAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return FirstCore(queryable, predicate, cancellationToken);
    }

    /// <summary>
    /// 异步返回序列中的第一个元素；若序列为空则返回默认值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中的第一个元素；若序列为空则返回 <c>default</c>。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T?> FirstOrDefaultAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return FirstOrDefaultCore(queryable, null, cancellationToken);
    }

    /// <summary>
    /// 异步返回序列中满足条件的第一个元素；若无匹配元素则返回默认值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的第一个元素；若无匹配元素则返回 <c>default</c>。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T?> FirstOrDefaultAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return FirstOrDefaultCore(queryable, predicate, cancellationToken);
    }

    /// <summary>
    /// 异步返回序列中的最后一个元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中的最后一个元素。</returns>
    /// <exception cref="NotSupportedException"><c>Last</c> 操作不在 SqlSugar 白名单支持范围内，调用时抛出。</exception>
    public virtual Task<T> LastAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.Last));
    }

    /// <summary>
    /// 异步返回序列中满足条件的最后一个元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的最后一个元素。</returns>
    /// <exception cref="NotSupportedException"><c>Last</c> 操作不在 SqlSugar 白名单支持范围内，调用时抛出。</exception>
    public virtual Task<T> LastAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.Last));
    }

    /// <summary>
    /// 异步返回序列中的最后一个元素；若序列为空则返回默认值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中的最后一个元素；若序列为空则返回 <c>default</c>。</returns>
    /// <exception cref="NotSupportedException"><c>LastOrDefault</c> 操作不在 SqlSugar 白名单支持范围内，调用时抛出。</exception>
    public virtual Task<T?> LastOrDefaultAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.LastOrDefault));
    }

    /// <summary>
    /// 异步返回序列中满足条件的最后一个元素；若无匹配元素则返回默认值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的最后一个元素；若无匹配元素则返回 <c>default</c>。</returns>
    /// <exception cref="NotSupportedException"><c>LastOrDefault</c> 操作不在 SqlSugar 白名单支持范围内，调用时抛出。</exception>
    public virtual Task<T?> LastOrDefaultAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        throw SqlSugarQueryProvider.Unsupported(nameof(Queryable.LastOrDefault));
    }

    /// <summary>
    /// 异步返回序列中的唯一元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中的唯一元素。</returns>
    /// <exception cref="InvalidOperationException">序列或匹配结果为空、或包含多于一个元素时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T> SingleAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, null, false, cancellationToken)!;
    }

    /// <summary>
    /// 异步返回序列中满足条件的唯一元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的唯一元素。</returns>
    /// <exception cref="InvalidOperationException">序列或匹配结果为空、或包含多于一个元素时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T> SingleAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, predicate, false, cancellationToken)!;
    }

    /// <summary>
    /// 异步返回序列中的唯一元素；若序列为空则返回默认值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列中的唯一元素；若序列为空则返回 <c>default</c>。</returns>
    /// <exception cref="InvalidOperationException">序列或匹配结果包含多于一个元素时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T?> SingleOrDefaultAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, null, true, cancellationToken);
    }

    /// <summary>
    /// 异步返回序列中满足条件的唯一元素；若无匹配元素则返回默认值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">用于筛选元素的谓词条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回满足条件的唯一元素；若无匹配元素则返回 <c>default</c>。</returns>
    /// <exception cref="InvalidOperationException">序列或匹配结果包含多于一个元素时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<T?> SingleOrDefaultAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return SingleCore(queryable, predicate, true, cancellationToken);
    }

    /// <summary>
    /// 异步计算序列元素的最小值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列元素的最小值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

    /// <summary>
    /// 异步计算投影值的最小值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <typeparam name="TResult">投影结果的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的最小值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

    /// <summary>
    /// 异步计算序列元素的最大值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回序列元素的最大值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

    /// <summary>
    /// 异步计算投影值的最大值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <typeparam name="TResult">投影结果的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的最大值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal> SumAsync(
        IQueryable<decimal> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<decimal, decimal>(source, Identity<decimal>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal?> SumAsync(
        IQueryable<decimal?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<decimal?, decimal?>(source, Identity<decimal?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, decimal>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, decimal?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<int> SumAsync(
        IQueryable<int> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<int, int>(source, Identity<int>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<int?> SumAsync(
        IQueryable<int?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<int?, int?>(source, Identity<int?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<int> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, int>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<int?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, int?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<long> SumAsync(
        IQueryable<long> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<long, long>(source, Identity<long>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<long?> SumAsync(
        IQueryable<long?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<long?, long?>(source, Identity<long?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<long> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, long>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<long?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, long?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> SumAsync(
        IQueryable<double> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<double, double>(source, Identity<double>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> SumAsync(
        IQueryable<double?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<double?, double?>(source, Identity<double?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float> SumAsync(
        IQueryable<float> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<float, float>(source, Identity<float>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的总和。
    /// </summary>
    /// <param name="source">要计算总和的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float?> SumAsync(
        IQueryable<float?> source,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<float?, float?>(source, Identity<float?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, float>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的总和。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float?> SumAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return SumCore<T, float?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal> AverageAsync(
        IQueryable<decimal> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<decimal, decimal>(source, Identity<decimal>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal?> AverageAsync(
        IQueryable<decimal?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<decimal?, decimal?>(source, Identity<decimal?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, decimal>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<decimal?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, decimal?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, decimal?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> AverageAsync(
        IQueryable<int> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<int, double>(source, Identity<int>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> AverageAsync(
        IQueryable<int?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<int?, double?>(source, Identity<int?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, int?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> AverageAsync(
        IQueryable<long> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<long, double>(source, Identity<long>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> AverageAsync(
        IQueryable<long?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<long?, double?>(source, Identity<long?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, long?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> AverageAsync(
        IQueryable<double> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<double, double>(source, Identity<double>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> AverageAsync(
        IQueryable<double?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<double?, double?>(source, Identity<double?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<double?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, double?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, double?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float> AverageAsync(
        IQueryable<float> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<float, float>(source, Identity<float>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算源序列元素的平均值。
    /// </summary>
    /// <param name="source">要计算平均值的源数值序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回源序列元素的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float?> AverageAsync(
        IQueryable<float?> source,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<float?, float?>(source, Identity<float?>(), cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, float>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步计算投影值的平均值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual Task<float?> AverageAsync<T>(
        IQueryable<T> queryable,
        Expression<Func<T, float?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        return AverageCore<T, float?>(queryable, selector, cancellationToken);
    }

    /// <summary>
    /// 异步将查询结果物化为列表。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回包含查询结果的 <see cref="List{T}"/>；无匹配元素时返回空列表。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual async Task<List<T>> ToListAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        var result = await Build(queryable).ToListAsync(cancellationToken);
        // 记录已物化实体的并发戳快照，供后续更新时执行乐观并发检查。
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    /// <summary>
    /// 异步将查询结果物化为数组。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回包含查询结果的数组；无匹配元素时返回空数组。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    public virtual async Task<T[]> ToArrayAsync<T>(
        IQueryable<T> queryable,
        CancellationToken cancellationToken = default
    )
    {
        // 复用列表物化与快照记录逻辑，再将结果复制为数组。
        return (await ToListAsync(queryable, cancellationToken)).ToArray();
    }

    /// <summary>
    /// 获取序列所属的 <see cref="SqlSugarQueryProvider"/>。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要检查的查询序列。</param>
    /// <returns>序列关联的 SqlSugar 查询提供程序。</returns>
    /// <exception cref="ArgumentException">序列的提供程序不是 <see cref="SqlSugarQueryProvider"/> 时抛出。</exception>
    private static SqlSugarQueryProvider Provider<T>(IQueryable<T> queryable)
    {
        return queryable.Provider as SqlSugarQueryProvider
            ?? throw new ArgumentException(
                "The queryable is not owned by SqlSugarQueryProvider.",
                nameof(queryable)
            );
    }

    /// <summary>
    /// 将序列的查询管道构建为 SqlSugar 原生查询。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要构建的查询序列。</param>
    /// <returns>应用查询管道中各操作后的 <see cref="ISugarQueryable{T}"/>。</returns>
    /// <exception cref="ArgumentException">序列不是 <see cref="SqlSugarQueryable{T}"/> 或其提供程序不匹配时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

    /// <summary>
    /// 通过求反谓词的 Any 查询异步计算 All 语义。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">需要被所有元素满足的条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后若不存在违反条件的元素则返回 <c>true</c>，否则返回 <c>false</c>。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
    private static async Task<bool> AllCore<T>(
        IQueryable<T> queryable,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken
    )
    {
        // SqlSugar 无直接对应的 AllAsync，利用「全部满足 p」等价于「不存在不满足 p」求反后执行 Any。
        var negated = Expression.Lambda<Func<T, bool>>(
            Expression.Not(predicate.Body),
            predicate.Parameters
        );
        return !await Build(queryable).AnyAsync(negated, cancellationToken);
    }

    /// <summary>
    /// 异步获取序列中满足可选条件的首个元素。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">可选的筛选谓词；为 <c>null</c> 时不附加筛选条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回首个匹配元素。</returns>
    /// <exception cref="InvalidOperationException">没有匹配元素时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

        // 只从数据库取前 1 行以减少传输量，再在内存中取首项或触发空序列异常。
        var result = (await query.Take(1).ToListAsync(cancellationToken)).First();
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    /// <summary>
    /// 异步获取序列中满足可选条件的首个元素；无匹配时返回默认值。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">可选的筛选谓词；为 <c>null</c> 时不附加筛选条件。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回首个匹配元素；无匹配元素时返回 <c>default</c>。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

        // 只取前 1 行限制返回规模，无匹配行时由 FirstOrDefault 返回默认值。
        var result = (await query.Take(1).ToListAsync(cancellationToken)).FirstOrDefault();
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    /// <summary>
    /// 异步获取满足可选条件的唯一元素，并由参数控制空结果行为。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="predicate">可选的筛选谓词；为 <c>null</c> 时不附加筛选条件。</param>
    /// <param name="orDefault">为 <c>true</c> 时空结果返回默认值；为 <c>false</c> 时空结果抛出异常。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回唯一匹配元素，或按 <paramref name="orDefault"/> 的设置返回默认值。</returns>
    /// <exception cref="InvalidOperationException">匹配结果多于一个元素，或要求非空但无匹配元素时抛出。</exception>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

        // 最多取 2 行即可在内存中同时判定「无匹配」与「多匹配」，避免拉取全部匹配行。
        var items = await query.Take(2).ToListAsync(cancellationToken);
        var result = orDefault ? items.SingleOrDefault() : items.Single();
        Provider(queryable).RememberMaterialized(result);
        return result;
    }

    /// <summary>
    /// 异步执行求和聚合的核心实现。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <typeparam name="TResult">聚合结果的数值类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的总和。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

    /// <summary>
    /// 异步执行求平均值聚合的核心实现。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <typeparam name="TResult">聚合结果的数值类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回投影值的平均值。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单不支持的 LINQ 操作或查询形状时抛出。</exception>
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

    /// <summary>
    /// 执行最小值、最大值、求和或平均值异步聚合的统一入口。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <typeparam name="TResult">聚合结果的类型。</typeparam>
    /// <param name="queryable">要查询的序列。</param>
    /// <param name="selector">指定聚合计算取值规则的投影表达式。</param>
    /// <param name="operation">聚合操作名称（<c>Min</c>、<c>Max</c>、<c>Sum</c> 或 <c>Average</c>）。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回聚合计算结果。</returns>
    /// <exception cref="NotSupportedException">指定的聚合操作或查询管道不被 SqlSugar 白名单支持时抛出。</exception>
    private static Task<TResult> AggregateCore<T, TResult>(
        IQueryable<T> queryable,
        LambdaExpression selector,
        string operation,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 恒等选择器表示直接聚合元素本身；若管道末尾是 Select，尝试剥离该投影下推到源列聚合。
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
                // 基于剥离末尾 Select 后的源管道执行聚合，并用原投影选择器在源列上计算目标值。
                return SqlSugarTerminalExecutor.ExecuteAggregateAsync<TResult>(
                    provider.BuildSugarQuery(sourcePipeline),
                    sourcePipeline.ElementType,
                    operation,
                    projectedSelector,
                    cancellationToken
                );
            }
        }

        // 非恒等选择器或无法剥离 Select 时走常规路径，先统一选择器返回类型再调用 SqlSugar 聚合 API。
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

    /// <summary>
    /// 构造参数与返回值相同的恒等选择器表达式。
    /// </summary>
    /// <typeparam name="T">序列元素的类型。</typeparam>
    /// <returns>返回原参数的恒等表达式树。</returns>
    private static Expression<Func<T, T>> Identity<T>()
    {
        var parameter = Expression.Parameter(typeof(T), "x");
        return Expression.Lambda<Func<T, T>>(parameter, parameter);
    }

    /// <summary>
    /// 将投影表达式的返回类型转换为指定的结果类型。
    /// </summary>
    /// <typeparam name="T">输入序列元素的类型。</typeparam>
    /// <typeparam name="TResult">目标结果类型。</typeparam>
    /// <param name="selector">原始投影表达式。</param>
    /// <returns>返回类型为 <c>TResult</c> 的新投影表达式；原返回类型不一致时包装类型转换节点。</returns>
    private static Expression<Func<T, TResult>> ConvertResult<T, TResult>(LambdaExpression selector)
    {
        // 例如 Average 的 int 选择器需包装 Convert 节点转为 double，以匹配目标委托返回类型。
        var body =
            selector.Body.Type == typeof(TResult)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(TResult));
        return Expression.Lambda<Func<T, TResult>>(body, selector.Parameters);
    }
}
