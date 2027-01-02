using System;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.MultiTenancy;

/// <summary>
/// 持久化在宿主库中的租户注册表记录，用于驱动 ABP 的 <see cref="Volo.Abp.MultiTenancy.ITenantStore"/>。
/// </summary>
/// <remarks>
/// 不实现 <see cref="Volo.Abp.MultiTenancy.IMultiTenant"/> 与 <c>ISoftDelete</c>：该表属于跨租户的宿主侧注册信息。
/// 各租户的连接串字典以 JSON 文本形式存储在 <see cref="ConnectionStringsJson"/> 列中。
/// </remarks>
[SugarTable(TableName)]
public class SqlSugarTenantRecord : IEntity<Guid>
{
    /// <summary>
    /// 租户注册表的固定表名。
    /// </summary>
    public const string TableName = "AbpSqlSugarTenants";

    /// <inheritdoc />
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    /// <summary>
    /// 租户名称。
    /// </summary>
    [SugarColumn(Length = 128)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 规范化后的租户名称（默认大写），用于按名称检索。
    /// </summary>
    [SugarColumn(Length = 128)]
    public string NormalizedName { get; set; } = string.Empty;

    /// <summary>
    /// 租户是否启用；未启用时仍返回配置记录，由 ABP 上层判定并抛出未激活异常。
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 连接串字典序列化后的 JSON 文本；为空或空白时视为未配置专属连接串。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public string? ConnectionStringsJson { get; set; }

    /// <summary>
    /// 关联的版本 ID（可选）。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public Guid? EditionId { get; set; }

    /// <inheritdoc />
    public object?[] GetKeys()
    {
        return new object?[] { Id };
    }

    /// <inheritdoc />
    public string? GetObjectKey()
    {
        return Id.ToString();
    }
}
