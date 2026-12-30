namespace Volo.Abp.SqlSugar.Example.Shared;

public record CreateWarehouseRequest(string Code, string Name, string Sku, int Quantity);

public record RenameWarehouseRequest(string NewName);
