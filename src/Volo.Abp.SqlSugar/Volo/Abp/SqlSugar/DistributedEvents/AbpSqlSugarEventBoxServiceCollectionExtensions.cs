using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp.Domain.Entities.Events.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Registers the SqlSugar distributed event box infrastructure.
/// </summary>
public static class AbpSqlSugarEventBoxServiceCollectionExtensions
{
    /// <summary>
    /// Registers open-generic outbox/inbox implementations and excludes their records
    /// from automatic entity-to-event publication.
    /// </summary>
    public static void ConfigureSqlSugarEventBoxes(this IServiceCollection services)
    {
        services.TryAddTransient(typeof(SqlSugarDbContextEventOutbox<>));
        services.TryAddTransient(typeof(SqlSugarDbContextEventInbox<>));

        services.Configure<AbpDistributedEntityEventOptions>(options =>
        {
            options.IgnoredEventSelectors.Add<OutgoingEventRecord>();
            options.IgnoredEventSelectors.Add<IncomingEventRecord>();
        });
    }
}
