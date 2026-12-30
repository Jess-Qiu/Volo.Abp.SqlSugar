using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace Volo.Abp.SqlSugar.Linq;

/// <summary>
/// Describes the whitelisted operations applied on top of a filtered SqlSugar root query.
/// </summary>
public abstract class SqlSugarQueryPipeline
{
    internal SqlSugarQueryPipeline(
        Type rootType,
        Type elementType,
        IReadOnlyList<SqlSugarQueryOperation> operations
    )
    {
        RootType = rootType;
        ElementType = elementType;
        Operations = operations;
    }

    /// <summary>
    /// Gets the root entity type.
    /// </summary>
    public Type RootType { get; }

    /// <summary>
    /// Gets the current query element type.
    /// </summary>
    public Type ElementType { get; }

    internal IReadOnlyList<SqlSugarQueryOperation> Operations { get; }
}

/// <summary>
/// A strongly typed SqlSugar LINQ operation pipeline.
/// </summary>
public sealed class SqlSugarQueryPipeline<T> : SqlSugarQueryPipeline
{
    internal SqlSugarQueryPipeline()
        : base(typeof(T), typeof(T), Array.Empty<SqlSugarQueryOperation>()) { }

    internal SqlSugarQueryPipeline(Type rootType, IReadOnlyList<SqlSugarQueryOperation> operations)
        : base(rootType, typeof(T), operations) { }
}

internal sealed class SqlSugarQueryOperation
{
    public SqlSugarQueryOperation(
        string name,
        Type sourceType,
        Type resultType,
        LambdaExpression? lambda = null,
        int value = 0
    )
    {
        Name = name;
        SourceType = sourceType;
        ResultType = resultType;
        Lambda = lambda;
        Value = value;
    }

    public string Name { get; }

    public Type SourceType { get; }

    public Type ResultType { get; }

    public LambdaExpression? Lambda { get; }

    public int Value { get; }
}
