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
/// 将白名单内的 LINQ 调用链翻译为 SqlSugar 原生流式接口调用。
/// </summary>
/// <remarks>
/// SqlSugar 的 <c>ISugarQueryable</c> 不实现 <c>IQueryable</c>，因此本提供器用操作管道暂存链式调用，在枚举或聚合执行时才真正访问数据库；白名单外操作一律抛出 <see cref="NotSupportedException"/>，避免生成错误 SQL。
/// </remarks>
public sealed class SqlSugarQueryProvider : IQueryProvider
{
    // 每次执行都通过工厂获取全新的、已应用数据过滤的根查询，避免跨执行复用 SqlSugar 查询内部状态。
    private readonly Func<Type, object> _rootQueryFactory;

    // 记录已物化实体的并发戳快照，供 ABP 更新并发校验使用。
    private readonly SqlSugarConcurrencyStampSnapshot _concurrencyStampSnapshot;

    /// <summary>
    /// 初始化查询提供器及其根查询工厂与并发戳快照。
    /// </summary>
    /// <param name="rootQueryFactory">按根实体类型创建原生查询的委托。</param>
    /// <param name="concurrencyStampSnapshot">实体并发戳快照实例。</param>
    private SqlSugarQueryProvider(
        Func<Type, object> rootQueryFactory,
        SqlSugarConcurrencyStampSnapshot concurrencyStampSnapshot
    )
    {
        _rootQueryFactory = rootQueryFactory;
        _concurrencyStampSnapshot = concurrencyStampSnapshot;
    }

    /// <summary>
    /// 创建查询提供器，其工厂在每次执行时都返回新的、已应用数据过滤的根查询。
    /// </summary>
    /// <typeparam name="TRoot">根查询对应的实体类型。</typeparam>
    /// <param name="rootQueryFactory">创建根类型对应的 SqlSugar 原生查询的工厂委托。</param>
    /// <param name="concurrencyStampSnapshot">用于记录查询物化实体并发戳的快照实例。</param>
    /// <returns>配置完成的 <see cref="SqlSugarQueryProvider"/> 实例。</returns>
    /// <exception cref="ArgumentNullException">任一参数为 null 时抛出。</exception>
    /// <exception cref="InvalidOperationException">执行时请求的根查询类型与声明的 TRoot 不一致时抛出。</exception>
    public static SqlSugarQueryProvider Create<TRoot>(
        Func<ISugarQueryable<TRoot>> rootQueryFactory,
        SqlSugarConcurrencyStampSnapshot concurrencyStampSnapshot
    )
    {
        Check.NotNull(rootQueryFactory, nameof(rootQueryFactory));
        Check.NotNull(concurrencyStampSnapshot, nameof(concurrencyStampSnapshot));

        // 根工厂只响应对原始根实体类型的请求；Select 只改变管道 ElementType，不改变 RootType，因此投影后仍能正确取根查询。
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

    /// <summary>
    /// 根据非泛型表达式创建查询对象，元素类型取表达式结果类型的最后一个泛型实参。
    /// </summary>
    /// <param name="expression">表示链式查询节点的表达式树。</param>
    /// <returns>包装暂存操作管道的非泛型 <see cref="IQueryable"/> 对象。</returns>
    /// <exception cref="NotSupportedException">表达式不是受支持的方法调用或操作不在白名单内时抛出。</exception>
    /// <remarks>内部通过反射分派到泛型重载，并解包反射异常以保留原始异常堆栈。</remarks>
    public IQueryable CreateQuery(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        try
        {
            // Queryable 返回类型形如 IQueryable<TElement>，取最后一个泛型实参作为目标元素类型并调用泛型核心方法。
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
            // 反射 Invoke 会把目标方法抛出的异常包装成 TargetInvocationException，解包后重抛以保留原始调用栈。
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// 解析链式 LINQ 方法调用并返回追加了当前操作的新查询对象，不立即执行 SQL。
    /// </summary>
    /// <typeparam name="TElement">当前链式节点输出的元素类型。</typeparam>
    /// <param name="expression">当前 LINQ 方法调用表达式。</param>
    /// <returns>携带新操作管道的 <see cref="SqlSugarQueryable{TElement}"/> 查询对象。</returns>
    /// <exception cref="NotSupportedException">操作不在链式白名单内，或源查询不属于本适配器时抛出。</exception>
    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        // 常量表达式即根查询或已包装的查询对象，直接复用其现有管道构造目标类型视图。
        if (expression is ConstantExpression { Value: ISqlSugarQueryableAdapter adapter })
        {
            return new SqlSugarQueryable<TElement>(
                this,
                (SqlSugarQueryPipeline<TElement>)adapter.Pipeline
            );
        }

        // 从源参数提取上游管道，再把本次解析出的操作拼接到副本末尾，保持链式节点延迟物化。
        var call = RequireMethodCall(expression);
        var source = GetSourcePipeline(call);
        var operation = CreateChainOperation(call, typeof(TElement));
        // 必须新建列表而非修改 source.Operations：上游 IQueryable 可能被多个分支复用，原地修改会污染其他查询。
        var operations = new List<SqlSugarQueryOperation>(source.Operations) { operation };

        return new SqlSugarQueryable<TElement>(
            this,
            new SqlSugarQueryPipeline<TElement>(source.RootType, operations)
        );
    }

    /// <summary>
    /// 同步执行终端查询表达式并返回物化结果。
    /// </summary>
    /// <param name="expression">终端方法调用表达式，或直接枚举的根查询常量表达式。</param>
    /// <returns>物化后的实体、列表或聚合标量结果。</returns>
    /// <exception cref="NotSupportedException">终端操作不在白名单内时抛出。</exception>
    public object? Execute(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        // 终端方法调用的返回值类型即表达式 Type；非方法调用（直接枚举）以 object 兜底。
        var resultType = expression is MethodCallExpression call ? call.Type : typeof(object);
        return ExecuteInternal(expression, resultType);
    }

    /// <summary>
    /// 同步执行终端查询表达式并返回指定类型的结果。
    /// </summary>
    /// <typeparam name="TResult">期望的返回结果类型。</typeparam>
    /// <param name="expression">终端方法调用或查询常量表达式。</param>
    /// <returns>转换后的 <typeparamref name="TResult"/> 类型物化结果。</returns>
    /// <exception cref="NotSupportedException">终端操作不在白名单内时抛出。</exception>
    public TResult Execute<TResult>(Expression expression)
    {
        Check.NotNull(expression, nameof(expression));

        return (TResult)ExecuteInternal(expression, typeof(TResult))!;
    }

    /// <summary>
    /// 创建空操作列表的根查询对象，供仓储首次暴露查询入口使用。
    /// </summary>
    /// <typeparam name="TElement">根查询元素类型。</typeparam>
    /// <returns>处于初始状态的查询对象。</returns>
    internal IQueryable<TElement> CreateRootQuery<TElement>()
    {
        return new SqlSugarQueryable<TElement>(this, new SqlSugarQueryPipeline<TElement>());
    }

    /// <summary>
    /// 将强类型管道重放为 SqlSugar 原生查询接口。
    /// </summary>
    /// <typeparam name="T">当前查询元素类型。</typeparam>
    /// <param name="pipeline">待执行的查询管道。</param>
    /// <returns>应用全部暂存操作后的 <c>ISugarQueryable</c> 实例。</returns>
    internal ISugarQueryable<T> BuildSugarQuery<T>(SqlSugarQueryPipeline<T> pipeline)
    {
        return (ISugarQueryable<T>)BuildSugarQuery((SqlSugarQueryPipeline)pipeline);
    }

    /// <summary>
    /// 记录物化结果中实体的并发戳，供后续更新的并发检查比对。
    /// </summary>
    /// <param name="value">查询物化得到的单个实体或实体序列，非实体内容会被忽略。</param>
    internal void RememberMaterialized(object? value)
    {
        if (value is IEntity entity)
        {
            _concurrencyStampSnapshot.Remember(entity);
            return;
        }

        // string 也实现 IEnumerable，需显式排除，避免把字符串字符当作序列元素遍历。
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

    /// <summary>
    /// 非泛型入口反射调用的泛型桥接方法。
    /// </summary>
    /// <typeparam name="TElement">目标查询元素类型。</typeparam>
    /// <param name="expression">链式查询表达式。</param>
    /// <returns>强类型查询对象。</returns>
    private IQueryable<TElement> CreateQueryCore<TElement>(Expression expression)
    {
        return CreateQuery<TElement>(expression);
    }

    /// <summary>
    /// 从全新根查询开始按序重放管道中的所有操作，构建 SqlSugar 原生查询。
    /// </summary>
    /// <param name="pipeline">包含根类型与操作列表的非泛型管道。</param>
    /// <returns>应用操作后的 SqlSugar 查询对象（运行时类型随投影变化）。</returns>
    internal object BuildSugarQuery(SqlSugarQueryPipeline pipeline)
    {
        // 每次物化都重新调用工厂获取干净根查询，避免 SqlSugar 查询对象被上一次 Where/Skip 修改后串扰。
        object query = _rootQueryFactory(pipeline.RootType);
        // Select 会把查询对象从 ISugarQueryable<TSource> 切换为 ISugarQueryable<TResult>，因此用 object 承接每一步返回值。
        foreach (var operation in pipeline.Operations)
        {
            query = SqlSugarQueryOperationApplier.Apply(query, operation);
        }

        return query;
    }

    /// <summary>
    /// 尝试将末尾带 Select 的管道拆分为源管道与聚合选择器，使聚合下推到数据库执行。
    /// </summary>
    /// <param name="pipeline">完整的链式操作管道。</param>
    /// <param name="operation">终端聚合方法名称。</param>
    /// <param name="sourcePipeline">可拆分时输出移除末尾 Select 后的源类型管道。</param>
    /// <param name="selector">可拆分时输出末尾 Select 的 Lambda 选择器，供聚合 API 使用。</param>
    /// <returns>操作属于支持的聚合且末节点为 Select 时返回 true，否则返回 false。</returns>
    internal bool TryBuildProjectedAggregateQuery(
        SqlSugarQueryPipeline pipeline,
        string operation,
        out SqlSugarQueryPipeline sourcePipeline,
        out LambdaExpression selector
    )
    {
        sourcePipeline = null!;
        selector = null!;

        // 仅白名单内的四种聚合支持把前置 Select 选择器下推为聚合参数，其余操作直接返回 false。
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

        // 原管道 ElementType 是 Select 投影后的类型，需按 Select 的 SourceType 用反射重建非泛型基类实例。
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

    /// <summary>
    /// 解析终端执行所需的管道与方法节点，分派到 SQL 侧执行并记录并发戳。
    /// </summary>
    /// <param name="expression">待执行的表达式树。</param>
    /// <param name="resultType">期望的结果类型，用于聚合返回类型匹配。</param>
    /// <returns>物化后的标量、实体或列表结果。</returns>
    private object? ExecuteInternal(Expression expression, Type resultType)
    {
        SqlSugarQueryPipeline pipeline;
        MethodCallExpression? terminal = null;

        // 常量级查询没有终端方法节点，后续 terminal 传 null 表示整表枚举（受已有管道约束）。
        if (expression is ConstantExpression { Value: ISqlSugarQueryableAdapter adapter })
        {
            pipeline = adapter.Pipeline;
        }
        else
        {
            // 其余情况必须是链式方法调用：Arg0 定位源管道，当前调用本身即终端操作。
            terminal = RequireMethodCall(expression);
            pipeline = GetSourcePipeline(terminal);
        }

        object? result;
        // 处理「source.Select(x => x.Col).Sum()」这类无选择器参数的聚合：不先 Select 拉列，而是把投影 Lambda 直接传给聚合 SQL。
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
            // 常规路径先完整重放链式管道得到 SqlSugar 查询，再由终端执行器调用同步聚合/取数方法。
            var query = BuildSugarQuery(pipeline);
            result = SqlSugarTerminalExecutor.Execute(
                query,
                pipeline.ElementType,
                resultType,
                terminal
            );
        }

        // 同步路径统一在返回前记录并发戳；异步路径由 SqlSugarAsyncQueryableProvider 自行记录。
        RememberMaterialized(result);
        return result;
    }

    /// <summary>
    /// 从方法调用第一个参数中提取本适配器暂存的源管道。
    /// </summary>
    /// <param name="call">链式或终端方法调用表达式。</param>
    /// <returns>源查询对应的操作管道。</returns>
    /// <exception cref="NotSupportedException">第一个参数不是本适配器查询常量（如外部 IQueryable 子查询源）时抛出。</exception>
    private static SqlSugarQueryPipeline GetSourcePipeline(MethodCallExpression call)
    {
        // 本适配器的 Expression 恒为指向自身常量的 ConstantExpression，非此形态说明接入了外部 LINQ 源，拒绝拼接以防生成错误 SQL。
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

    /// <summary>
    /// 按链式白名单方法名把 LINQ 调用解析为可暂存的操作描述。
    /// </summary>
    /// <param name="call">链式方法调用表达式。</param>
    /// <param name="resultType">当前节点输出的元素类型。</param>
    /// <returns>包含源类型、结果类型及 Lambda 或常量值的操作描述。</returns>
    /// <exception cref="NotSupportedException">方法名不在白名单、Skip/Take 参数不是常量整数或 Lambda 无法提取时抛出。</exception>
    private static SqlSugarQueryOperation CreateChainOperation(
        MethodCallExpression call,
        Type resultType
    )
    {
        // 假定调用来自 Queryable 扩展方法，第一个泛型实参即为源元素类型 TSource。
        var sourceType = call.Method.GetGenericArguments()[0];
        var name = call.Method.Name;

        // 仅放行下列方法名；Distinct、GroupBy、Join 等未实现的方法全部落入 default 抛错，绝不静默降级。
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
                // Select 的 resultType 来自调用方泛型实参，SourceType 保留投影前类型，重放时据此选择双泛型参数方法。
                return new SqlSugarQueryOperation(name, sourceType, resultType, GetLambda(call, 1));
            case nameof(Queryable.Skip):
            case nameof(Queryable.Take):
                // 只接受 ConstantExpression 的 int 值；捕获变量闭包属于 MemberExpression，不擅自编译求值而直接拒绝。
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

    /// <summary>
    /// 要求表达式必须是方法调用节点，否则视为非白名单形态。
    /// </summary>
    /// <param name="expression">待检查的表达式。</param>
    /// <returns>类型转换后的 <see cref="MethodCallExpression"/>。</returns>
    /// <exception cref="NotSupportedException">表达式不是方法调用节点时抛出，并提示改用原生 SqlSugar 查询入口。</exception>
    private static MethodCallExpression RequireMethodCall(Expression expression)
    {
        return expression as MethodCallExpression
            ?? throw new NotSupportedException(
                $"The expression '{expression}' is not supported by the SqlSugar LINQ adapter. "
                    + "Use GetSugarQueryableAsync() for native SqlSugar queries."
            );
    }

    /// <summary>
    /// 提取指定参数位置的 Lambda 表达式，并剥离 Queryable 参数外层的 Quote 包装。
    /// </summary>
    /// <param name="call">包含 Lambda 参数的方法调用。</param>
    /// <param name="index">Lambda 参数在参数列表中的索引（实例 LINQ 扩展方法中为 1）。</param>
    /// <returns>解包后的 <see cref="LambdaExpression"/>。</returns>
    /// <exception cref="NotSupportedException">目标参数不是 Lambda 表达式时抛出。</exception>
    internal static LambdaExpression GetLambda(MethodCallExpression call, int index)
    {
        var expression = call.Arguments[index];
        // Queryable 的形参是 Expression<Func<...>>，在方法调用表达式里会被 Quote 节点包裹；剥掉 Quote 后才能还原 LambdaExpression 传给 SqlSugar。
        while (expression is UnaryExpression { NodeType: ExpressionType.Quote } unary)
        {
            expression = unary.Operand;
        }

        return expression as LambdaExpression
            ?? throw new NotSupportedException(
                $"The {call.Method.Name} lambda could not be adapted to SqlSugar."
            );
    }

    /// <summary>
    /// 构造统一的「不支持操作」异常，附带原生 SqlSugar 查询的建议提示。
    /// </summary>
    /// <param name="operation">不被支持的 LINQ 操作名称。</param>
    /// <returns>包含明确操作名与迁移建议的 <see cref="NotSupportedException"/>。</returns>
    internal static NotSupportedException Unsupported(string operation)
    {
        return new NotSupportedException(
            $"LINQ operation '{operation}' is not supported by the SqlSugar whitelist adapter. "
                + "Use GetSugarQueryableAsync() for native SqlSugar queries."
        );
    }
}

/// <summary>
/// 将单个暂存的链式操作应用到 SqlSugar 原生查询对象上。
/// </summary>
internal static class SqlSugarQueryOperationApplier
{
    // 缓存两个泛型方法的 MethodInfo，避免每次应用操作都重新扫描方法元数据。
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

    /// <summary>
    /// 根据操作名称选择泛型应用方法并执行，保持管道重放时的运行时类型正确。
    /// </summary>
    /// <param name="query">当前步骤输入的 SqlSugar 查询对象。</param>
    /// <param name="operation">待应用的链式操作描述。</param>
    /// <returns>应用该操作后的新 SqlSugar 查询对象。</returns>
    public static object Apply(object query, SqlSugarQueryOperation operation)
    {
        // Select 需要 TSource 与 TResult 两个泛型实参完成元素类型切换，其余操作只需 TSource。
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
            // 解包目标方法内部抛出的 SqlSugar 或转换异常，避免调用方只能看到反射包装异常。
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// 应用不改变元素类型的链式操作（过滤、排序、分页）。
    /// </summary>
    /// <typeparam name="T">当前查询元素类型。</typeparam>
    /// <param name="query">输入的 SqlSugar 查询。</param>
    /// <param name="operation">链式操作描述。</param>
    /// <returns>应用后的 SqlSugar 查询。</returns>
    /// <exception cref="NotSupportedException">操作名称不在非投影白名单内时抛出。</exception>
    private static object ApplyCore<T>(ISugarQueryable<T> query, SqlSugarQueryOperation operation)
    {
        // ThenBy 与 OrderBy 均调用 SqlSugar OrderBy：SqlSugar 在连续调用排序接口时按顺序累加排序键；Where 直接传入原生表达式树。
        // 操作严格按管道顺序执行，因此投影前的 OrderBy 作用于源列，投影后的 OrderBy 则作用于 Select 后的结果集。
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

    /// <summary>
    /// 应用投影操作并把查询的元素类型从 TSource 切换为 TResult。
    /// </summary>
    /// <typeparam name="TSource">投影前的源元素类型。</typeparam>
    /// <typeparam name="TResult">投影后的目标元素类型。</typeparam>
    /// <param name="query">源类型的 SqlSugar 查询。</param>
    /// <param name="operation">携带投影 Lambda 的链式操作。</param>
    /// <returns>投影后的 SqlSugar 查询对象。</returns>
    private static object ApplySelect<TSource, TResult>(
        ISugarQueryable<TSource> query,
        SqlSugarQueryOperation operation
    )
    {
        // 直接调用 SqlSugar 强类型 Select(Expression<Func<TSource, TResult>>)，由 SqlSugar 生成 SELECT 投影列，不在内存中做投影。
        return query.Select((Expression<Func<TSource, TResult>>)operation.Lambda!);
    }

    /// <summary>
    /// 将排序键 Lambda 的返回类型统一转换为 object，以匹配 SqlSugar 排序接口签名。
    /// </summary>
    /// <typeparam name="T">当前查询元素类型。</typeparam>
    /// <param name="selector">原始排序键 Lambda 表达式。</param>
    /// <returns>返回类型为 object 的排序键 Lambda 表达式。</returns>
    private static Expression<Func<T, object>> ToObjectSelector<T>(LambdaExpression selector)
    {
        // 值类型排序键需补一个 Convert 装箱节点；已是 object 时直接复用原 Body，避免多余转换节点干扰 SQL 解析。
        var body =
            selector.Body.Type == typeof(object)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(object));
        return Expression.Lambda<Func<T, object>>(body, selector.Parameters);
    }
}

/// <summary>
/// 执行查询管道的同步终端操作与投影聚合，并为异步聚合提供对应的重放入口。
/// </summary>
internal static class SqlSugarTerminalExecutor
{
    // 缓存三个终端核心泛型方法的反射句柄，分别对应普通终端、投影聚合同步与异步入口。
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

    /// <summary>
    /// 在指定源查询上同步执行带选择器的 Min、Max、Sum、Average 聚合。
    /// </summary>
    /// <param name="query">已剥离末尾投影的源查询对象。</param>
    /// <param name="sourceType">聚合输入的源元素类型。</param>
    /// <param name="resultType">聚合结果的类型。</param>
    /// <param name="operation">聚合方法名称。</param>
    /// <param name="selector">聚合列选择器 Lambda。</param>
    /// <returns>数据库侧计算出的聚合结果。</returns>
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

    /// <summary>
    /// 在指定源查询上异步执行带选择器的聚合，供异步提供器下推投影聚合调用。
    /// </summary>
    /// <typeparam name="TResult">聚合结果类型。</typeparam>
    /// <param name="query">已剥离末尾投影的源查询对象。</param>
    /// <param name="sourceType">聚合输入的源元素类型。</param>
    /// <param name="operation">聚合方法名称。</param>
    /// <param name="selector">聚合列选择器 Lambda。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回数据库侧计算的聚合结果。</returns>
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

    /// <summary>
    /// 调用 SqlSugar 同步聚合接口执行指定操作。
    /// </summary>
    /// <typeparam name="TSource">源元素类型。</typeparam>
    /// <typeparam name="TResult">聚合结果类型。</typeparam>
    /// <param name="query">源类型查询。</param>
    /// <param name="operation">聚合操作名称。</param>
    /// <param name="selector">聚合列选择器。</param>
    /// <returns>聚合计算结果。</returns>
    /// <exception cref="NotSupportedException">聚合名称不属于 Min、Max、Sum、Average 时抛出。</exception>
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

    /// <summary>
    /// 调用 SqlSugar 异步聚合接口执行指定操作。
    /// </summary>
    /// <typeparam name="TSource">源元素类型。</typeparam>
    /// <typeparam name="TResult">聚合结果类型。</typeparam>
    /// <param name="query">源类型查询。</param>
    /// <param name="operation">聚合操作名称。</param>
    /// <param name="selector">聚合列选择器。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回聚合计算结果。</returns>
    /// <exception cref="NotSupportedException">聚合名称不属于白名单时抛出。</exception>
    private static Task<TResult> ExecuteAggregateAsyncCore<TSource, TResult>(
        ISugarQueryable<TSource> query,
        string operation,
        LambdaExpression selector,
        CancellationToken cancellationToken
    )
    {
        var typedSelector = ConvertAggregateSelector<TSource, TResult>(selector);
        // SqlSugar 各聚合异步重载对 CancellationToken 的支持签名不同，此处按实际可用重载传入令牌。
        return operation switch
        {
            nameof(Queryable.Min) => query.MinAsync(typedSelector),
            nameof(Queryable.Max) => query.MaxAsync(typedSelector, cancellationToken),
            nameof(Queryable.Sum) => query.SumAsync(typedSelector),
            nameof(Queryable.Average) => query.AvgAsync(typedSelector),
            _ => throw SqlSugarQueryProvider.Unsupported(operation),
        };
    }

    /// <summary>
    /// 将聚合选择器转换为 SqlSugar 要求的强类型 Expression。
    /// </summary>
    /// <typeparam name="TSource">源元素类型。</typeparam>
    /// <typeparam name="TResult">聚合目标值类型。</typeparam>
    /// <param name="selector">原始 Lambda 选择器。</param>
    /// <returns>类型对齐后的聚合选择器表达式。</returns>
    private static Expression<Func<TSource, TResult>> ConvertAggregateSelector<TSource, TResult>(
        LambdaExpression selector
    )
    {
        // 当聚合结果类型与 Lambda 返回类型存在数值或可空提升差异时插入 Convert 节点对齐类型。
        var body =
            selector.Body.Type == typeof(TResult)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(TResult));
        return Expression.Lambda<Func<TSource, TResult>>(body, selector.Parameters);
    }

    /// <summary>
    /// 在指定查询上同步执行枚举或终端方法。
    /// </summary>
    /// <param name="query">重放链式管道后得到的 SqlSugar 查询对象。</param>
    /// <param name="elementType">当前查询的元素类型。</param>
    /// <param name="resultType">终端操作的期望返回类型。</param>
    /// <param name="terminal">终端方法调用表达式；为 null 表示直接物化整个查询列表。</param>
    /// <returns>同步物化后的查询或聚合结果。</returns>
    public static object? Execute(
        object query,
        Type elementType,
        Type resultType,
        MethodCallExpression? terminal
    )
    {
        try
        {
            // 反射分派到强类型 ExecuteCore 后，内部 Lambda 直接以 Expression<Func<...>> 交给 SqlSugar，不下拉全表在内存过滤。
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

    /// <summary>
    /// 以强类型调用 SqlSugar 同步 API 完成枚举或白名单终端操作。
    /// </summary>
    /// <typeparam name="T">当前查询元素类型。</typeparam>
    /// <typeparam name="TResult">聚合结果类型。</typeparam>
    /// <param name="query">目标 SqlSugar 查询。</param>
    /// <param name="terminal">终端方法调用表达式，为 null 时直接取列表。</param>
    /// <returns>物化后的实体、列表、布尔值或数值结果。</returns>
    /// <exception cref="NotSupportedException">终端方法名不在白名单内时抛出。</exception>
    /// <remarks>
    /// First、FirstOrDefault 通过 Take(1) 在 SQL 侧限量后取回最多 1 行，再用内存 LINQ to Objects 的 First 方法判空取值；
    /// Single、SingleOrDefault 通过 Take(2) 取回最多 2 行后由内存 LINQ to Objects 判断唯一性。
    /// 异步列表与普通终端查询由 <see cref="SqlSugarAsyncQueryableProvider"/> 调用 Build 后直接走 SqlSugar 的 Async 接口，本类只承担同步入口及聚合下推辅助。
    /// </remarks>
    private static object? ExecuteCore<T, TResult>(
        ISugarQueryable<T> query,
        MethodCallExpression? terminal
    )
    {
        if (terminal == null)
        {
            return query.ToList();
        }

        // 以下 case 仅覆盖白名单终端方法：Any、All、Count、First/Single 与聚合均生成 SQL 执行，禁止内存全量拉取替代。
        switch (terminal.Method.Name)
        {
            case nameof(Queryable.Any):
                return ApplyPredicate(query, terminal).Any();
            case nameof(Queryable.All):
                // All 等价于「不存在违反条件的行」，对谓词取反后交给 SqlSugar Any 查询再取反，避免拉取数据到内存判断。
                return !query.Any(
                    Negate((Expression<Func<T, bool>>)SqlSugarQueryProvider.GetLambda(terminal, 1))
                );
            case nameof(Queryable.Count):
                return ApplyPredicate(query, terminal).Count();
            case nameof(Queryable.LongCount):
                // SqlSugar Count 返回 int，LongCount 在 SQL 计数完成后转换为 long。
                return Convert.ToInt64(ApplyPredicate(query, terminal).Count());
            case nameof(Queryable.First):
                return ApplyPredicate(query, terminal).Take(1).ToList().First();
            case nameof(Queryable.FirstOrDefault):
                return ApplyPredicate(query, terminal).Take(1).ToList().FirstOrDefault();
            case nameof(Queryable.Single):
                // 只取最多 2 行即可判定是否多于一条，兼顾 SQL 限量与 LINQ to Objects 的唯一性异常语义。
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

    /// <summary>
    /// 若终端方法自身带有谓词参数，则先追加到 SqlSugar 查询上。
    /// </summary>
    /// <typeparam name="T">当前查询元素类型。</typeparam>
    /// <param name="query">目标 SqlSugar 查询。</param>
    /// <param name="terminal">终端方法调用表达式。</param>
    /// <returns>追加谓词后的查询，或原查询（无谓词重载）。</returns>
    private static ISugarQueryable<T> ApplyPredicate<T>(
        ISugarQueryable<T> query,
        MethodCallExpression terminal
    )
    {
        // 区分带 predicate 与不带 predicate 的重载：参数数大于 1（源 + 谓词）时才追加 Where，谓词仍在 SQL 侧过滤。
        return terminal.Arguments.Count > 1
            ? query.Where((Expression<Func<T, bool>>)SqlSugarQueryProvider.GetLambda(terminal, 1))
            : query;
    }

    /// <summary>
    /// 构造谓词的否定形式表达式，供 All 转换为 SQL 查询使用。
    /// </summary>
    /// <typeparam name="T">实体或元素类型。</typeparam>
    /// <param name="predicate">原始谓词表达式。</param>
    /// <returns>逻辑取反后的 Lambda 表达式。</returns>
    private static Expression<Func<T, bool>> Negate<T>(Expression<Func<T, bool>> predicate)
    {
        return Expression.Lambda<Func<T, bool>>(
            Expression.Not(predicate.Body),
            predicate.Parameters
        );
    }

    /// <summary>
    /// 提取或构造聚合列选择器，并将其返回类型对齐到聚合结果类型。
    /// </summary>
    /// <typeparam name="T">源元素类型。</typeparam>
    /// <typeparam name="TResult">聚合结果类型。</typeparam>
    /// <param name="terminal">聚合终端方法调用。</param>
    /// <returns>传给 SqlSugar 聚合方法的强类型选择器表达式。</returns>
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
            // 无选择器重载（直接对元素本身聚合）构造恒等 Lambda x => x，SqlSugar 会把参数 x 映射为对应列。
            var parameter = Expression.Parameter(typeof(T), "x");
            selector = Expression.Lambda<Func<T, T>>(parameter, parameter);
        }

        // 对可空数值或隐式数值提升场景补充 Convert 节点，保证表达式树签名与聚合方法泛型参数完全一致。
        var body =
            selector.Body.Type == typeof(TResult)
                ? selector.Body
                : Expression.Convert(selector.Body, typeof(TResult));
        return Expression.Lambda<Func<T, TResult>>(body, selector.Parameters);
    }
}
