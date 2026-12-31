using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace Volo.Abp.SqlSugar.Linq;

/// <summary>
/// 描述在已过滤的 SqlSugar 根查询之上按顺序暂存的链式白名单操作管道。
/// </summary>
/// <remarks>
/// 管道仅保存不可变的操作描述列表，不持有已编译委托或执行中的 SqlSugar 查询对象；真正访问数据库时才按列表顺序重放操作。
/// </remarks>
public abstract class SqlSugarQueryPipeline
{
    /// <summary>
    /// 初始化查询管道的公共状态。
    /// </summary>
    /// <param name="rootType">根查询对应的实体类型，Select 投影后仍保持不变。</param>
    /// <param name="elementType">当前管道末端的元素类型，投影后与根类型不同。</param>
    /// <param name="operations">按 LINQ 调用顺序排列的操作描述列表。</param>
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
    /// 获取根实体类型。
    /// </summary>
    public Type RootType { get; }

    /// <summary>
    /// 获取当前查询元素类型。
    /// </summary>
    public Type ElementType { get; }

    // 按序保存已解析的链式节点；每次追加新操作都生成新列表，保证上游查询对象可被安全复用。
    internal IReadOnlyList<SqlSugarQueryOperation> Operations { get; }
}

/// <summary>
/// 表示强类型的 SqlSugar LINQ 操作管道。
/// </summary>
/// <typeparam name="T">当前管道末端的元素类型，用于泛型上下文中的类型安全转换。</typeparam>
public sealed class SqlSugarQueryPipeline<T> : SqlSugarQueryPipeline
{
    /// <summary>
    /// 创建无链式操作的根查询管道，根类型与当前元素类型均为 T。
    /// </summary>
    internal SqlSugarQueryPipeline()
        : base(typeof(T), typeof(T), Array.Empty<SqlSugarQueryOperation>()) { }

    /// <summary>
    /// 基于指定根类型与操作列表创建管道，当前元素类型固定为泛型参数 T。
    /// </summary>
    /// <param name="rootType">根查询对应的实体类型。</param>
    /// <param name="operations">按调用顺序排列的操作描述列表。</param>
    internal SqlSugarQueryPipeline(Type rootType, IReadOnlyList<SqlSugarQueryOperation> operations)
        : base(rootType, typeof(T), operations) { }
}

/// <summary>
/// 记录单个已识别的 LINQ 链式操作及其参数，供执行阶段重放到 SqlSugar 原生接口。
/// </summary>
internal sealed class SqlSugarQueryOperation
{
    /// <summary>
    /// 初始化链式操作描述。
    /// </summary>
    /// <param name="name">LINQ 方法名称，如 Where、Select、Skip。</param>
    /// <param name="sourceType">该操作输入的元素类型。</param>
    /// <param name="resultType">该操作输出的元素类型。</param>
    /// <param name="lambda">条件、排序或投影 Lambda 表达式；非 Lambda 操作可为 null。</param>
    /// <param name="value">Skip 或 Take 使用的常量整数；其他操作默认值为 0。</param>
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

    /// <summary>
    /// 获取操作对应的 LINQ 方法名称。
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// 获取该操作作用前的源元素类型，重放时用于匹配泛型方法参数。
    /// </summary>
    public Type SourceType { get; }

    /// <summary>
    /// 获取该操作作用后的结果元素类型；Select 投影时与 SourceType 不同。
    /// </summary>
    public Type ResultType { get; }

    /// <summary>
    /// 获取暂存的 Lambda 表达式，执行时转换为 SqlSugar 方法要求的 Expression 泛型类型。
    /// </summary>
    public LambdaExpression? Lambda { get; }

    /// <summary>
    /// 获取 Skip 或 Take 对应的常量条数。
    /// </summary>
    public int Value { get; }
}
