using System;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.Example;

/// <summary>
/// 库存条目：不带多租户与软删除的简单实体，用于对照与事务演示。
/// </summary>
[SugarTable("StockItems")]
public class StockItem : IAggregateRoot<Guid>
{
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    public Guid WarehouseId { get; set; }

    public string Sku { get; set; } = string.Empty;

    public int Quantity { get; set; }

    public object?[] GetKeys() => new object?[] { Id };

    public string? GetObjectKey() => Id.ToString();
}
