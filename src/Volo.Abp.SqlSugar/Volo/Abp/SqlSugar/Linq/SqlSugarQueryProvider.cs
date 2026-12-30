using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories.SqlSugar;

namespace Volo.Abp.SqlSugar.Linq;

/// <summary>
/// Translates a whitelisted LINQ call chain into SqlSugar's native fluent API.
/// </summary>
public sealed class SqlSugarQueryProvider : IQueryProvider
{
    private readonly Func<Type, object> _rootQueryFactory;
    private readonly SqlSugarConcurrencyStampSnapshot _concurrencyStampSnapshot;

    private SqlSugarQueryProvider(
        Func<Type, object> rootQueryFactory,
        SqlSugarConcurrencyStampSnapshot concurrencyStampSnapshot
    )
    {
        _rootQueryFactory = rootQueryFactory;
        _concurrencyStampSnapshot = concurrencyStampSnapshot;
    }

    /// <summary>
    /// Creates a provider whose factory returns a new, data-filtered root query for every execution.
    /// </summary>
    public static SqlSugarQueryProvider Create<TRoot>(
        Func<ISugarQueryable<TRoot>> rootQueryFactory,
        SqlSugarConcurrencyStampSnapshot concurrencyStampSnapshot
    )
    {
        Check.NotNull(rootQueryFactory, nameof(rootQueryFactory));
        Check.NotNull(concurrencyStampSnapshot, nameof(concurrencyStampSnapshot));

        return new SqlSugarQueryProvider(
            requestedType =>
                requestedType == typeof(TRoot)
                    ? rootQueryFactory()
                    : throw new InvalidOperationException(
                        $"The SqlSugar root query is {typeof(TRoot).FullName}, but {requestedType.FullName} was requested."
                    ),
            concurrencyStampSnapshot
        );
    }

    /// <inheritdoc />
    public IQueryable CreateQuery(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        try
        {
            return (IQueryable)
                typeof(SqlSugarQueryProvider)
                    .GetMethod(
                        nameof(CreateQueryCore),
                        BindingFlags.NonPublic | BindingFlags.Instance
                    )!
                    .MakeGenericMethod(expression.Type.GetGenericArguments().Last())
                    .Invoke(this, new object[] { expression })!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    /// <inheritdoc />
    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        if (expression is ConstantExpression { Value: ISqlSugarQueryableAdapter adapter })
        {
            return new SqlSugarQueryable<TElement>(
                this,
                (SqlSugarQueryPipeline<TElement>)adapter.Pipeline
            );
        }

        var call = RequireMethodCall(expression);
        var source = GetSourcePipeline(call);
        var operation = CreateChainOperation(call, typeof(TElement));
        var operations = new List<SqlSugarQueryOperation>(source.Operations) { operation };

        return new SqlSugarQueryable<TElement>(
            this,
            new SqlSugarQueryPipeline<TElement>(source.RootType, operations)
        );
    }

    /// <inheritdoc />
    public object? Execute(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        var resultType = expression is MethodCallExpression call ? call.Type : typeof(object);
        return ExecuteInternal(expression, resultType);
    }

    /// <inheritdoc />
    public TResult Execute<TResult>(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        return (TResult)ExecuteInternal(expression, typeof(TResult))!;
    }

    internal IQueryable<TElement> CreateRootQuery<TElement>()
    {
        return new SqlSugarQueryable<TElement>(this, new SqlSugarQueryPipeline<TElement>());
    }

    internal ISugarQueryable<T> BuildSugarQuery<T>(SqlSugarQueryPipeline<T> pipeline)
    {
        return (ISugarQueryable<T>)BuildSugarQuery((SqlSugarQueryPipeline)pipeline);
    }

    internal void RememberMaterialized(object? value)
    {
        if (value is IEntity entity)
        {
            _concurrencyStampSnapshot.Remember(entity);
            return;
        }

        if (value is IEnumerable sequence and not string)
        {
            foreach (var item in sequence)
            {
                if (item is IEntity itemEntity)
                {
                    _concurrencyStampSnapshot.Remember(itemEntity);
                }
            }
        }
    }

    private IQueryable<TElement> CreateQueryCore<TElement>(Expression expression)
    {
        return CreateQuery<TElement>(expression);
    }

    internal object BuildSugarQuery(SqlSugarQueryPipeline pipeline)
    {
        object query = _rootQueryFactory(pipeline.RootType);
        foreach (var operation in pipeline.Operations)
        {
            query = SqlSugarQueryOperationApplier.Apply(query, operation);
        }

        return query;
    }

    internal bool TryBuildProjectedAggregateQuery(
        SqlSugarQueryPipeline pipeline,
        string operation,
        out SqlSugarQueryPipeline sourcePipeline,
        out LambdaExpression selector
    )
    {
        sourcePipeline = null!;
        selector = null!;

        if (
            operation != nameof(Queryable.Min)
            && operation != nameof(Queryable.Max)
            && operation != nameof(Queryable.Sum)
            && operation != nameof(Queryable.Average)
        )
        {
            return false;
        }

        var lastOperation = pipeline.Operations.LastOrDefault();
        if (lastOperation?.Name != nameof(Queryable.Select))
        {
            return false;
        }

        var operations = pipeline.Operations.Take(pipeline.Operations.Count - 1).ToArray();
        sourcePipeline = (SqlSugarQueryPipeline)
            Activator.CreateInstance(
                typeof(SqlSugarQueryPipeline<>).MakeGenericType(lastOperation.SourceType),
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                args: new object[] { pipeline.RootType, operations },
                culture: null
            )!;
        selector = lastOperation.Lambda!;
        return true;
    }

    private object? ExecuteInternal(Expression expression, Type resultType)
    {
        SqlSugarQueryPipeline pipeline;
        MethodCallExpression? terminal = null;

        if (expression is ConstantExpression { Value: ISqlSugarQueryableAdapter adapter })
        {
            pipeline = adapter.Pipeline;
        }
        else
        {
            terminal = RequireMethodCall(expression);
            pipeline = GetSourcePipeline(terminal);
        }

        object? result;
        if (
            terminal != null
            && terminal.Arguments.Count == 1
            && TryBuildProjectedAggregateQuery(
                pipeline,
                terminal.Method.Name,
                out var sourcePipeline,
                out var selector
            )
        )
        {
            var sourceQuery = BuildSugarQuery(sourcePipeline);
            result = SqlSugarTerminalExecutor.ExecuteAggregate(
                sourceQuery,
                sourcePipeline.ElementType,
                resultType,
                terminal.Method.Name,
                selector
            );
        }
        else
        {
            var query = BuildSugarQuery(pipeline);
            result = SqlSugarTerminalExecutor.Execute(
                query,
                pipeline.ElementType,
                resultType,
                terminal
            );
        }

        RememberMaterialized(result);
        return result;
    }

    private static SqlSugarQueryPipeline GetSourcePipeline(MethodCallExpression call)
    {
        if (
            call.Arguments.Count == 0
            || call.Arguments[0]
                is not ConstantExpression { Value: ISqlSugarQueryableAdapter adapter }
        )
        {
            throw Unsupported(call.Method.Name);
        }

        return adapter.Pipeline;
    }

    private static SqlSugarQueryOperation CreateChainOperation(
        MethodCallExpression call,
        Type resultType
    )
    {
        var sourceType = call.Method.GetGenericArguments()[0];
        var name = call.Method.Name;

        switch (name)
        {
            case nameof(Queryable.Where):
                return new SqlSugarQueryOperation(name, sourceType, resultType, GetLambda(call, 1));
            case nameof(Queryable.OrderBy):
            case nameof(Queryable.OrderByDescending):
            case nameof(Queryable.ThenBy):
            case nameof(Queryable.ThenByDescending):
                return new SqlSugarQueryOperation(name, sourceType, resultType, GetLambda(call, 1));
            case nameof(Queryable.Select):
                return new SqlSugarQueryOperation(name, sourceType, resultType, GetLambda(call, 1));
            case nameof(Queryable.Skip):
            case nameof(Queryable.Take):
                if (call.Arguments[1] is not ConstantExpression { Value: int value })
                {
                    throw new NotSupportedException(
                        $"SqlSugar {name} requires a constant integer count."
                    );
                }

                return new SqlSugarQueryOperation(name, sourceType, resultType, value: value);
            default:
                throw Unsupported(name);
        }
    }

    private static MethodCallExpression RequireMethodCall(Expression expression)
    {
        return expression as MethodCallExpression
            ?? throw new NotSupportedException(
                $"The expression '{expression}' is not supported by the SqlSugar LINQ adapter. "
                    + "Use GetSugarQueryableAsync() for native SqlSugar queries."
            );
    }

    internal static LambdaExpression GetLambda(MethodCallExpression call, int index)
    {
        var expression = call.Arguments[index];
        while (expression is UnaryExpression { NodeType: ExpressionType.Quote } unary)
        {
            expression = unary.Operand;
        }

        return expression as LambdaExpression
            ?? throw new NotSupportedException(
                $"The {call.Method.Name} lambda could not be adapted to SqlSugar."
            );
    }

    internal static NotSupportedException Unsupported(string operation)
    {
        return new NotSupportedException(
            $"LINQ operation '{operation}' is not supported by the SqlSugar whitelist adapter. "
                + "Use GetSugarQueryableAsync() for native SqlSugar queries."
        );
    }
}

internal static class SqlSugarQueryOperationApplier
{
    private static readonly MethodInfo ApplyCoreMethod =
        typeof(SqlSugarQueryOperationApplier).GetMethod(
            nameof(ApplyCore),
            BindingFlags.NonPublic | BindingFlags.Static
        )!;

    private static readonly MethodInfo ApplySelectMethod =
        typeof(SqlSugarQueryOperationApplier).GetMethod(
            nameof(ApplySelect),
            BindingFlags.NonPublic | BindingFlags.Static
        )!;

    public static object Apply(object query, SqlSugarQueryOperation operation)
    {
        var method =
            operation.Name == nameof(Queryable.Select)
                ? ApplySelectMethod.MakeGenericMethod(operation.SourceType, operation.ResultType)
                : ApplyCoreMethod.MakeGenericMethod(operation.SourceType);

        try
        {
            return method.Invoke(null, new[] { query, operation })!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static object ApplyCore<T>(ISugarQueryable<T> query, SqlSugarQueryOperation operation)
    {
        switch (operation.Name)
        {
            case nameof(Queryable.Where):
                return query.Where((Expression<Func<T, bool>>)operation.Lambda!);
            case nameof(Queryable.OrderBy):
            case nameof(Queryable.ThenBy):
                return query.OrderBy(ToObjectSelector<T>(operation.Lambda!), OrderByType.Asc);
            case nameof(Queryable.OrderByDescending):
            case nameof(Queryable.ThenByDescending):
                return query.OrderBy(ToObjectSelector<T>(operation.Lambda!), OrderByType.Desc);
            case nameof(Queryable.Skip):
                return query.Skip(operation.Value);
            case nameof(Queryable.Take):
                return query.Take(operation.Value);
            default:
                throw SqlSugarQueryProvider.Unsupported(operation.Name);
        }
    }

    private static object ApplySelect<TSource, TResult>(
        ISugarQueryable<TSource> query,
        SqlSugarQueryOperation operation
    )
    {
        return query.Select((Expression<Func<TSource, TResult>>)operation.Lambda!);
    }

    private static Expression<Func<T, object>> ToObjectSelector<T>(LambdaExpression selector)
    {
        var body =
            selector.Body.Type == typeof(object)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(object));
        return Expression.Lambda<Func<T, object>>(body, selector.Parameters);
    }
}

internal static class SqlSugarTerminalExecutor
{
    private static readonly MethodInfo ExecuteCoreMethod =
        typeof(SqlSugarTerminalExecutor).GetMethod(
            nameof(ExecuteCore),
            BindingFlags.NonPublic | BindingFlags.Static
        )!;

    private static readonly MethodInfo ExecuteAggregateCoreMethod =
        typeof(SqlSugarTerminalExecutor).GetMethod(
            nameof(ExecuteAggregateCore),
            BindingFlags.NonPublic | BindingFlags.Static
        )!;

    private static readonly MethodInfo ExecuteAggregateAsyncCoreMethod =
        typeof(SqlSugarTerminalExecutor).GetMethod(
            nameof(ExecuteAggregateAsyncCore),
            BindingFlags.NonPublic | BindingFlags.Static
        )!;

    public static object ExecuteAggregate(
        object query,
        Type sourceType,
        Type resultType,
        string operation,
        LambdaExpression selector
    )
    {
        try
        {
            return ExecuteAggregateCoreMethod
                .MakeGenericMethod(sourceType, resultType)
                .Invoke(null, new[] { query, operation, selector })!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    public static Task<TResult> ExecuteAggregateAsync<TResult>(
        object query,
        Type sourceType,
        string operation,
        LambdaExpression selector,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return (Task<TResult>)
                ExecuteAggregateAsyncCoreMethod
                    .MakeGenericMethod(sourceType, typeof(TResult))
                    .Invoke(null, new object[] { query, operation, selector, cancellationToken })!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static object ExecuteAggregateCore<TSource, TResult>(
        ISugarQueryable<TSource> query,
        string operation,
        LambdaExpression selector
    )
    {
        var typedSelector = ConvertAggregateSelector<TSource, TResult>(selector);
        return operation switch
        {
            nameof(Queryable.Min) => query.Min(typedSelector)!,
            nameof(Queryable.Max) => query.Max(typedSelector)!,
            nameof(Queryable.Sum) => query.Sum(typedSelector)!,
            nameof(Queryable.Average) => query.Avg(typedSelector)!,
            _ => throw SqlSugarQueryProvider.Unsupported(operation),
        };
    }

    private static Task<TResult> ExecuteAggregateAsyncCore<TSource, TResult>(
        ISugarQueryable<TSource> query,
        string operation,
        LambdaExpression selector,
        CancellationToken cancellationToken
    )
    {
        var typedSelector = ConvertAggregateSelector<TSource, TResult>(selector);
        return operation switch
        {
            nameof(Queryable.Min) => query.MinAsync(typedSelector),
            nameof(Queryable.Max) => query.MaxAsync(typedSelector, cancellationToken),
            nameof(Queryable.Sum) => query.SumAsync(typedSelector),
            nameof(Queryable.Average) => query.AvgAsync(typedSelector),
            _ => throw SqlSugarQueryProvider.Unsupported(operation),
        };
    }

    private static Expression<Func<TSource, TResult>> ConvertAggregateSelector<TSource, TResult>(
        LambdaExpression selector
    )
    {
        var body =
            selector.Body.Type == typeof(TResult)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(TResult));
        return Expression.Lambda<Func<TSource, TResult>>(body, selector.Parameters);
    }

    public static object? Execute(
        object query,
        Type elementType,
        Type resultType,
        MethodCallExpression? terminal
    )
    {
        try
        {
            return ExecuteCoreMethod
                .MakeGenericMethod(elementType, resultType)
                .Invoke(null, new[] { query, terminal });
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static object? ExecuteCore<T, TResult>(
        ISugarQueryable<T> query,
        MethodCallExpression? terminal
    )
    {
        if (terminal == null)
        {
            return query.ToList();
        }

        switch (terminal.Method.Name)
        {
            case nameof(Queryable.Any):
                return ApplyPredicate(query, terminal).Any();
            case nameof(Queryable.All):
                return !query.Any(
                    Negate((Expression<Func<T, bool>>)SqlSugarQueryProvider.GetLambda(terminal, 1))
                );
            case nameof(Queryable.Count):
                return ApplyPredicate(query, terminal).Count();
            case nameof(Queryable.LongCount):
                return Convert.ToInt64(ApplyPredicate(query, terminal).Count());
            case nameof(Queryable.First):
                return ApplyPredicate(query, terminal).Take(1).ToList().First();
            case nameof(Queryable.FirstOrDefault):
                return ApplyPredicate(query, terminal).Take(1).ToList().FirstOrDefault();
            case nameof(Queryable.Single):
                return ApplyPredicate(query, terminal).Take(2).ToList().Single();
            case nameof(Queryable.SingleOrDefault):
                return ApplyPredicate(query, terminal).Take(2).ToList().SingleOrDefault();
            case nameof(Queryable.Min):
                return query.Min(GetAggregateSelector<T, TResult>(terminal));
            case nameof(Queryable.Max):
                return query.Max(GetAggregateSelector<T, TResult>(terminal));
            case nameof(Queryable.Sum):
                return query.Sum(GetAggregateSelector<T, TResult>(terminal));
            case nameof(Queryable.Average):
                return query.Avg(GetAggregateSelector<T, TResult>(terminal));
            default:
                throw SqlSugarQueryProvider.Unsupported(terminal.Method.Name);
        }
    }

    private static ISugarQueryable<T> ApplyPredicate<T>(
        ISugarQueryable<T> query,
        MethodCallExpression terminal
    )
    {
        return terminal.Arguments.Count > 1
            ? query.Where((Expression<Func<T, bool>>)SqlSugarQueryProvider.GetLambda(terminal, 1))
            : query;
    }

    private static Expression<Func<T, bool>> Negate<T>(Expression<Func<T, bool>> predicate)
    {
        return Expression.Lambda<Func<T, bool>>(
            Expression.Not(predicate.Body),
            predicate.Parameters
        );
    }

    private static Expression<Func<T, TResult>> GetAggregateSelector<T, TResult>(
        MethodCallExpression terminal
    )
    {
        LambdaExpression selector;
        if (terminal.Arguments.Count > 1)
        {
            selector = SqlSugarQueryProvider.GetLambda(terminal, 1);
        }
        else
        {
            var parameter = Expression.Parameter(typeof(T), "x");
            selector = Expression.Lambda<Func<T, T>>(parameter, parameter);
        }

        var body =
            selector.Body.Type == typeof(TResult)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(TResult));
        return Expression.Lambda<Func<T, TResult>>(body, selector.Parameters);
    }
}
