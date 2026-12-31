namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 创建仓库并初始化库存的请求参数记录。
/// </summary>
/// <param name="Code">仓库编码。</param>
/// <param name="Name">仓库名称。</param>
/// <param name="Sku">初始库存商品的 SKU 编码。</param>
/// <param name="Quantity">初始库存数量。</param>
public record CreateWarehouseRequest(string Code, string Name, string Sku, int Quantity);

/// <summary>
/// 仓库更名的请求参数记录。
/// </summary>
/// <param name="NewName">新的仓库名称。</param>
public record RenameWarehouseRequest(string NewName);
