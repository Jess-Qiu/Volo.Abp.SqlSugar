using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;

namespace Volo.Abp.SqlSugar.Linq;

/// <summary>
/// 在 SqlSugar 白名单操作管道之上提供 <see cref="IOrderedQueryable{T}"/> 门面。
/// </summary>
/// <typeparam name="T">当前查询链输出元素的类型，Select 投影后会随新查询对象改变。</typeparam>
public sealed class SqlSugarQueryable<T> : IOrderedQueryable<T>, ISqlSugarQueryableAdapter
{
    // 表达式树固定为指向当前实例的常量节点，真正的链式操作记录保存在 Pipeline 中供提供器读取。
    private readonly Expression _expression;

    /// <summary>
    /// 初始化指定查询管道对应的查询对象。
    /// </summary>
    /// <param name="provider">负责解析和执行该查询的提供器。</param>
    /// <param name="pipeline">累积当前查询链操作的管道状态。</param>
    internal SqlSugarQueryable(SqlSugarQueryProvider provider, SqlSugarQueryPipeline<T> pipeline)
    {
        Provider = provider;
        Pipeline = pipeline;
        _expression = Expression.Constant(this);
    }

    /// <summary>
    /// 获取当前查询元素类型，即泛型参数 T 的运行时类型。
    /// </summary>
    public Type ElementType => typeof(T);

    /// <summary>
    /// 获取该查询的表达式树节点，此处恒为指向当前实例的 <see cref="ConstantExpression"/>。
    /// </summary>
    public Expression Expression => _expression;

    /// <summary>
    /// 获取负责解释和执行查询表达式的查询提供器。
    /// </summary>
    public IQueryProvider Provider { get; }

    // 强类型管道供异步提供器直接构建 SqlSugar 查询，避免再走一遍表达式解析。
    internal SqlSugarQueryPipeline<T> Pipeline { get; }

    // 非泛型接口实现供提供器在不关心当前元素类型时读取管道基类。
    SqlSugarQueryPipeline ISqlSugarQueryableAdapter.Pipeline => Pipeline;

    /// <summary>
    /// 同步执行当前查询管道并返回结果枚举器。
    /// </summary>
    /// <returns>包含已物化查询结果的泛型枚举器。</returns>
    /// <remarks>
    /// 枚举 IQueryable 在此会有意触发同步数据库访问；ABP 应用中异步 IO 应优先使用 <c>IAsyncQueryableProvider</c> 或仓储异步扩展方法。
    /// </remarks>
    public IEnumerator<T> GetEnumerator()
    {
        // 同步枚举会有意执行同步数据库 IO；异步场景应通过仓储异步扩展进入 SqlSugarAsyncQueryableProvider。
        return Provider.Execute<IEnumerable<T>>(Expression).GetEnumerator();
    }

    /// <summary>
    /// 返回非泛型枚举器，内部委托给泛型枚举方法。
    /// </summary>
    /// <returns>包含已物化查询结果的非泛型枚举器。</returns>
    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

/// <summary>
/// 内部适配接口，用于向提供器暴露非泛型查询管道并标识本适配器创建的查询对象。
/// </summary>
internal interface ISqlSugarQueryableAdapter
{
    // 获取当前查询对象累积的操作管道，供表达式解析时回溯来源。
    SqlSugarQueryPipeline Pipeline { get; }
}
