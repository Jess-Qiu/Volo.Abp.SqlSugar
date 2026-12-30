using System;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 不带多租户与软删除的简单实体，用于对照测试与跨上下文事务验证。
/// </summary>
[SugarTable("SecondTestEntities")]
public class SecondTestEntity : IAggregateRoot<Guid>
{
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public object?[] GetKeys()
    {
        return new object?[] { Id };
    }

    public string? GetObjectKey()
    {
        return Id.ToString();
    }
}
