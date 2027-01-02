using System;
using System.Collections.Generic;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;

namespace Volo.Abp.SqlSugar.Example.TenantStore;

/// <summary>
/// 租户注册记录的新增/更新请求体；与 <see cref="TenantConfiguration"/> 解耦，避免非空引用属性触发隐式必填校验。
/// </summary>
public class TenantRecordInput
{
    /// <summary>
    /// 可选指定的租户 ID（如用于覆盖同名/同 Id 的静态配置）；为 <see cref="Guid.Empty"/> 时由服务端生成。
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// 租户名称（必填）。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 可选的规范化名称；留空时由 Provider 自动按名称规范化生成。
    /// </summary>
    public string? NormalizedName { get; set; }

    /// <summary>
    /// 是否启用，默认 true。
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 可选的版本 ID。
    /// </summary>
    public Guid? EditionId { get; set; }

    /// <summary>
    /// 该租户的连接串字典（键为逻辑连接名，如 <c>Default</c>）。
    /// </summary>
    public Dictionary<string, string?>? ConnectionStrings { get; set; }

    /// <summary>
    /// 转换为 ABP <see cref="TenantConfiguration"/> 供 Provider 管理器处理。
    /// </summary>
    /// <param name="id">可选的租户 ID；为空或为 <see cref="Guid.Empty"/> 时由管理器生成新 GUID。</param>
    /// <returns>转换后的租户配置对象。</returns>
    public TenantConfiguration ToConfiguration(Guid? id = null)
    {
        var configuration = new TenantConfiguration(
            id.GetValueOrDefault(),
            Name,
            NormalizedName ?? string.Empty,
            EditionId
        )
        {
            IsActive = IsActive,
            ConnectionStrings = new ConnectionStrings(),
        };

        if (ConnectionStrings != null)
        {
            foreach (var pair in ConnectionStrings)
            {
                configuration.ConnectionStrings[pair.Key] = pair.Value;
            }
        }

        return configuration;
    }
}
