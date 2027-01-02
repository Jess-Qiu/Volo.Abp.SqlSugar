using System;
using System.Collections.Generic;
using System.Text.Json;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;

namespace Volo.Abp.SqlSugar.MultiTenancy.Internal;

/// <summary>
/// 租户实体记录与 ABP <see cref="TenantConfiguration"/> 之间的映射与深拷贝帮助类。
/// </summary>
internal static class SqlSugarTenantMapper
{
    public static TenantConfiguration ToConfiguration(SqlSugarTenantRecord record)
    {
        return new TenantConfiguration(
            record.Id,
            record.Name,
            record.NormalizedName,
            record.EditionId
        )
        {
            IsActive = record.IsActive,
            ConnectionStrings = DeserializeConnectionStrings(record.ConnectionStringsJson),
        };
    }

    public static SqlSugarTenantRecord ToRecord(
        TenantConfiguration configuration,
        string normalizedName
    )
    {
        return new SqlSugarTenantRecord
        {
            Id = configuration.Id,
            Name = configuration.Name,
            NormalizedName = normalizedName,
            IsActive = configuration.IsActive,
            EditionId = configuration.EditionId,
            ConnectionStringsJson = SerializeConnectionStrings(configuration.ConnectionStrings),
        };
    }

    public static TenantConfiguration Clone(TenantConfiguration configuration)
    {
        // ABP 构造函数对 Name/NormalizedName 有非空校验，而 JSON 反序列化可能未填写 NormalizedName，需先兜底空串。
        var copy = new TenantConfiguration(
            configuration.Id,
            configuration.Name ?? string.Empty,
            configuration.NormalizedName ?? string.Empty,
            configuration.EditionId
        )
        {
            IsActive = configuration.IsActive,
        };

        var copiedStrings = new ConnectionStrings();
        if (configuration.ConnectionStrings != null)
        {
            foreach (var pair in configuration.ConnectionStrings)
            {
                copiedStrings[pair.Key] = pair.Value;
            }
        }

        copy.ConnectionStrings = copiedStrings;
        return copy;
    }

    public static List<TenantConfiguration> CloneList(IEnumerable<TenantConfiguration> items)
    {
        var result = new List<TenantConfiguration>();
        foreach (var item in items)
        {
            result.Add(Clone(item));
        }

        return result;
    }

    /// <summary>
    /// 先放入配置文件租户作为基础，再叠加数据库租户：同 Id 或同规范化名称的记录以数据库版本替换。
    /// </summary>
    public static List<TenantConfiguration> MergeConfigurations(
        IEnumerable<TenantConfiguration> configItems,
        IEnumerable<TenantConfiguration> dbItems,
        Func<string?, string?> normalize
    )
    {
        var merged = new List<TenantConfiguration>();
        foreach (var item in configItems)
        {
            UpsertByIdOrName(merged, NormalizeForMerge(item, normalize));
        }

        foreach (var item in dbItems)
        {
            UpsertByIdOrName(merged, NormalizeForMerge(item, normalize));
        }

        return merged;
    }

    private static TenantConfiguration NormalizeForMerge(
        TenantConfiguration item,
        Func<string?, string?> normalize
    )
    {
        var normalizedName = string.IsNullOrWhiteSpace(item.NormalizedName)
            ? normalize(item.Name)
            : normalize(item.NormalizedName);
        var copy = Clone(item);
        copy.NormalizedName = normalizedName ?? item.Name.ToUpperInvariant();
        return copy;
    }

    private static void UpsertByIdOrName(
        List<TenantConfiguration> target,
        TenantConfiguration incoming
    )
    {
        // 同 Id 或同规范化名称的旧项先移除，避免出现“Id 不同但规范化名称重复”的两条并存记录。
        target.RemoveAll(existing =>
            existing.Id == incoming.Id
            || (
                !string.IsNullOrWhiteSpace(incoming.NormalizedName)
                && string.Equals(
                    existing.NormalizedName,
                    incoming.NormalizedName,
                    StringComparison.Ordinal
                )
            )
        );
        target.Add(incoming);
    }

    private static string SerializeConnectionStrings(ConnectionStrings? connectionStrings)
    {
        var dictionary = new Dictionary<string, string?>();
        if (connectionStrings != null)
        {
            foreach (var pair in connectionStrings)
            {
                dictionary[pair.Key] = pair.Value;
            }
        }

        return JsonSerializer.Serialize(dictionary);
    }

    private static ConnectionStrings DeserializeConnectionStrings(string? json)
    {
        var result = new ConnectionStrings();
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        var dictionary = JsonSerializer.Deserialize<Dictionary<string, string?>>(json);
        if (dictionary == null)
        {
            return result;
        }

        foreach (var pair in dictionary)
        {
            result[pair.Key] = pair.Value;
        }

        return result;
    }
}
