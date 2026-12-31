using System;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 库存项实体：映射到 <c>StockItems</c> 表，通过 <see cref="WarehouseId"/> 关联所属仓库。
/// </summary>
/// <remarks>
/// 直接实现 <c>IAggregateRoot&lt;Guid&gt;</c> 接口而未继承 ABP 实体基类；未实现 <c>IMultiTenant</c>，因此查询不做多租户过滤。
/// </remarks>
[SugarTable("StockItems")]
public class StockItem : IAggregateRoot<Guid>
{
    /// <summary>
    /// 库存项主键，由 <c>[SugarColumn(IsPrimaryKey = true)]</c> 指定为主键列。
    /// </summary>
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    /// <summary>
    /// 所属仓库的主键 ID。
    /// </summary>
    public Guid WarehouseId { get; set; }

    /// <summary>
    /// 商品 SKU 编码。
    /// </summary>
    public string Sku { get; set; } = string.Empty;

    /// <summary>
    /// 当前库存数量。
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>
    /// 获取实体主键数组（实现 ABP <c>IEntity</c> 接口约定）。
    /// </summary>
    /// <returns>包含 <see cref="Id"/> 的单元素数组。</returns>
    public object?[] GetKeys() => new object?[] { Id };

    /// <summary>
    /// 获取字符串形式的主键，供 ABP 审计与事件日志标识实体。
    /// </summary>
    /// <returns>主键的字符串表示。</returns>
    public string? GetObjectKey() => Id.ToString();
}
