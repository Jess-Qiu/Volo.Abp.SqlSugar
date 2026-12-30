using System;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.Example.Shared;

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
