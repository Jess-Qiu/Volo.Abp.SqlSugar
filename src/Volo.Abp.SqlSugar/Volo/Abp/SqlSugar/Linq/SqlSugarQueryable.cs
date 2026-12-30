using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;

namespace Volo.Abp.SqlSugar.Linq;

/// <summary>
/// An <see cref="IOrderedQueryable{T}"/> facade over a whitelisted SqlSugar operation pipeline.
/// </summary>
public sealed class SqlSugarQueryable<T> : IOrderedQueryable<T>, ISqlSugarQueryableAdapter
{
    private readonly Expression _expression;

    internal SqlSugarQueryable(SqlSugarQueryProvider provider, SqlSugarQueryPipeline<T> pipeline)
    {
        Provider = provider;
        Pipeline = pipeline;
        _expression = Expression.Constant(this);
    }

    /// <inheritdoc />
    public Type ElementType => typeof(T);

    /// <inheritdoc />
    public Expression Expression => _expression;

    /// <inheritdoc />
    public IQueryProvider Provider { get; }

    internal SqlSugarQueryPipeline<T> Pipeline { get; }

    SqlSugarQueryPipeline ISqlSugarQueryableAdapter.Pipeline => Pipeline;

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator()
    {
        // Deliberate synchronous database access for IQueryable enumeration. ABP applications
        // should prefer IAsyncQueryableProvider/RepositoryAsyncExtensions for asynchronous IO.
        return Provider.Execute<IEnumerable<T>>(Expression).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

internal interface ISqlSugarQueryableAdapter
{
    SqlSugarQueryPipeline Pipeline { get; }
}
