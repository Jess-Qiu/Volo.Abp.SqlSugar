using System;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.Example;

/// <summary>
/// 库存条目：不带多租户与软删除的简单实体，用于对照与事务演示。
/// </summary>
/// <remarks>
/// 未实现 <c>IMultiTenant</c> 与 <c>ISoftDelete</c>，因此仓储过滤器不会为它拼接 TenantId 或 IsDeleted 条件，删除时为物理删除。
/// </remarks>
[SugarTable("StockItems")]
public class StockItem : IAggregateRoot<Guid>
{
    /// <summary>
    /// 实体主键，实现 <c>IEntity&lt;Guid&gt;</c> 契约并映射为主键列。
    /// </summary>
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    /// <summary>
    /// 所属仓库的主键（逻辑外键，关联 <see cref="Warehouse.Id"/>）。
    /// </summary>
    public Guid WarehouseId { get; set; }

    /// <summary>
    /// 库存对应的商品 SKU 编码。
    /// </summary>
    public string Sku { get; set; } = string.Empty;

    /// <summary>
    /// 当前库存数量。
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>
    /// 获取实体的主键值数组。
    /// </summary>
    /// <returns>包含单个 <see cref="Id"/> 值的主键数组。</returns>
    public object?[] GetKeys() => new object?[] { Id };

    /// <summary>
    /// 获取字符串形式的主键值。
    /// </summary>
    /// <returns>主键 <see cref="Id"/> 的字符串表示。</returns>
    public string? GetObjectKey() => Id.ToString();
}
