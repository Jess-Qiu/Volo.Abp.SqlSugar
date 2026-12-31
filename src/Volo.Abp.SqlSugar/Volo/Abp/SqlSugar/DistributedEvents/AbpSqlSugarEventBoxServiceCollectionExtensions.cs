using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp.Domain.Entities.Events.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 注册 SqlSugar 分布式事件盒（Outbox/Inbox）基础设施的服务集合扩展。
/// </summary>
public static class AbpSqlSugarEventBoxServiceCollectionExtensions
{
    /// <summary>
    /// 注册开放泛型的 Outbox/Inbox 实现，并将其记录实体排除在自动实体事件发布之外。
    /// </summary>
    /// <param name="services">应用服务集合。</param>
    public static void ConfigureSqlSugarEventBoxes(this IServiceCollection services)
    {
        services.TryAddTransient(typeof(SqlSugarDbContextEventOutbox<>));
        services.TryAddTransient(typeof(SqlSugarDbContextEventInbox<>));

        services.Configure<AbpDistributedEntityEventOptions>(options =>
        {
            // 事件记录表自身的写入若再触发分布式实体事件，会造成 Outbox/Inbox 消息递归放大。
            options.IgnoredEventSelectors.Add<OutgoingEventRecord>();
            options.IgnoredEventSelectors.Add<IncomingEventRecord>();
        });
    }
}
