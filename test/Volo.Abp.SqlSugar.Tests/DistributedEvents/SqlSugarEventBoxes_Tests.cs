using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Volo.Abp.EventBus.Distributed;
using Volo.Abp.SqlSugar.DistributedEvents;
using Volo.Abp.Timing;
using Volo.Abp.Uow;
using Xunit;

namespace Volo.Abp.SqlSugar.DistributedEvents;

public class SqlSugarEventBoxes_Tests : SqlSugarTestBase
{
    private readonly SqlSugarDbContextEventOutbox<SqlSugarTestDbContext> _outbox;
    private readonly SqlSugarDbContextEventInbox<SqlSugarTestDbContext> _inbox;
    private readonly IUnitOfWorkManager _unitOfWorkManager;
    private readonly IClock _clock;

    public SqlSugarEventBoxes_Tests()
    {
        _outbox = GetRequiredService<SqlSugarDbContextEventOutbox<SqlSugarTestDbContext>>();
        _inbox = GetRequiredService<SqlSugarDbContextEventInbox<SqlSugarTestDbContext>>();
        _unitOfWorkManager = GetRequiredService<IUnitOfWorkManager>();
        _clock = GetRequiredService<IClock>();
    }

    protected override void BeforeAddApplication(IServiceCollection services)
    {
        base.BeforeAddApplication(services);

        services.Configure<AbpDistributedEventBusOptions>(options =>
        {
            options.Outboxes.Configure(config =>
            {
                config.UseSqlSugar<SqlSugarTestDbContext>();
                config.IsSendingEnabled = false;
            });
            options.Inboxes.Configure(config =>
            {
                config.UseSqlSugar<SqlSugarTestDbContext>();
                config.IsProcessingEnabled = false;
            });
        });
    }

    protected override void AfterInitialize()
    {
        base.AfterInitialize();
        using var client = CreateIndependentClient();
        client.CodeFirst.InitTables(typeof(OutgoingEventRecord), typeof(IncomingEventRecord));
    }

    [Fact]
    public async Task Outbox_Enqueue_Should_Be_Visible_In_The_Transaction_And_After_Commit()
    {
        var outgoing = CreateOutgoing("committed", _clock.Now);

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            await _outbox.EnqueueAsync(outgoing);

            var pending = await _outbox.GetWaitingEventsAsync(10);
            pending.Count.ShouldBe(1);
            pending.Single().Id.ShouldBe(outgoing.Id);
            pending.Single().EventName.ShouldBe("committed");
            pending.Single().EventData.ShouldBe(outgoing.EventData);

            await uow.CompleteAsync();
        }

        using var client = CreateIndependentClient();
        var stored = await client
            .Queryable<OutgoingEventRecord>()
            .SingleAsync(x => x.Id == outgoing.Id);
        stored.ShouldNotBeNull();
        stored.EventName.ShouldBe("committed");
        stored.EventData.ShouldBe(outgoing.EventData);
    }

    [Fact]
    public async Task Outbox_Waiting_Filter_Limit_Order_And_Physical_Deletes_Should_Work()
    {
        var first = CreateOutgoing("first", _clock.Now.AddMinutes(-3));
        var second = CreateOutgoing("second", _clock.Now.AddMinutes(-2));
        var third = CreateOutgoing("third", _clock.Now.AddMinutes(-1));

        await WithUnitOfWorkAsync(async () =>
        {
            await _outbox.EnqueueAsync(third);
            await _outbox.EnqueueAsync(first);
            await _outbox.EnqueueAsync(second);
        });

        await WithUnitOfWorkAsync(async () =>
        {
            var waiting = await _outbox.GetWaitingEventsAsync(2);
            waiting.Select(x => x.Id).ShouldBe(new[] { first.Id, second.Id });

            var filtered = await _outbox.GetWaitingEventsAsync(10, x => x.EventName == "second");
            filtered.Single().Id.ShouldBe(second.Id);

            await _outbox.DeleteAsync(first.Id);
            await _outbox.DeleteManyAsync(new[] { second.Id, third.Id });
            (await _outbox.GetWaitingEventsAsync(10)).ShouldBeEmpty();
        });

        using var client = CreateIndependentClient();
        (await client.Queryable<OutgoingEventRecord>().CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Outbox_Enqueue_Should_Roll_Back_With_The_UnitOfWork()
    {
        var outgoing = CreateOutgoing("rolled-back", _clock.Now);

        using (_unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            await _outbox.EnqueueAsync(outgoing);
            (await _outbox.GetWaitingEventsAsync(10)).Count.ShouldBe(1);
            // Do not complete the unit of work.
        }

        using var client = CreateIndependentClient();
        (
            await client
                .Queryable<OutgoingEventRecord>()
                .Where(x => x.Id == outgoing.Id)
                .CountAsync()
        ).ShouldBe(0);
    }

    [Fact]
    public async Task Inbox_Idempotency_And_Status_Transitions_Should_Persist()
    {
        var processed = CreateIncoming("processed", _clock.Now);
        var retry = CreateIncoming("retry", _clock.Now);
        var discarded = CreateIncoming("discarded", _clock.Now);
        var nextRetryTime = _clock.Now.AddMinutes(10);
        var beforeHandling = _clock.Now;

        await WithUnitOfWorkAsync(async () =>
        {
            await _inbox.EnqueueAsync(processed);
            await _inbox.EnqueueAsync(retry);
            await _inbox.EnqueueAsync(discarded);

            (await _inbox.ExistsByMessageIdAsync(processed.MessageId)).ShouldBeTrue();
            (await _inbox.ExistsByMessageIdAsync("missing")).ShouldBeFalse();

            await _inbox.MarkAsProcessedAsync(processed.Id);
            await _inbox.RetryLaterAsync(retry.Id, 3, nextRetryTime);
            await _inbox.MarkAsDiscardAsync(discarded.Id);
        });

        var afterHandling = _clock.Now;
        using var client = CreateIndependentClient();
        var records = await client.Queryable<IncomingEventRecord>().ToListAsync();

        var processedRecord = records.Single(x => x.Id == processed.Id);
        processedRecord.Status.ShouldBe(IncomingEventStatus.Processed);
        processedRecord.HandledTime.ShouldNotBeNull();
        processedRecord.HandledTime.Value.ShouldBeGreaterThanOrEqualTo(beforeHandling);
        processedRecord.HandledTime.Value.ShouldBeLessThanOrEqualTo(afterHandling);

        var retryRecord = records.Single(x => x.Id == retry.Id);
        retryRecord.Status.ShouldBe(IncomingEventStatus.Pending);
        retryRecord.RetryCount.ShouldBe(3);
        retryRecord.NextRetryTime.ShouldBe(nextRetryTime);

        var discardedRecord = records.Single(x => x.Id == discarded.Id);
        discardedRecord.Status.ShouldBe(IncomingEventStatus.Discarded);
        discardedRecord.HandledTime.ShouldNotBeNull();

        await WithUnitOfWorkAsync(async () =>
        {
            (await _inbox.GetWaitingEventsAsync(10)).ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task Inbox_Waiting_And_Old_Event_Cleanup_Should_Use_Status_Due_Time_And_Retention()
    {
        var now = _clock.Now;
        var pendingOld = CreateIncoming("pending-old", now.AddHours(-6));
        var pendingDue = CreateIncoming(
            "pending-due",
            now.AddHours(-5),
            nextRetryTime: now.AddMinutes(-1)
        );
        var pendingFuture = CreateIncoming(
            "pending-future",
            now.AddHours(-4),
            nextRetryTime: now.AddHours(1)
        );
        var processedOld = CreateIncoming(
            "processed-old",
            now.AddHours(-3),
            IncomingEventStatus.Processed,
            now.AddHours(-3)
        );
        var discardedOld = CreateIncoming(
            "discarded-old",
            now.AddHours(-2),
            IncomingEventStatus.Discarded,
            now.AddHours(-2)
        );
        var processedRecent = CreateIncoming(
            "processed-recent",
            now.AddMinutes(-30),
            IncomingEventStatus.Processed,
            now.AddMinutes(-30)
        );

        await WithUnitOfWorkAsync(async () =>
        {
            foreach (
                var incoming in new[]
                {
                    pendingOld,
                    pendingDue,
                    pendingFuture,
                    processedOld,
                    discardedOld,
                    processedRecent,
                }
            )
            {
                await _inbox.EnqueueAsync(incoming);
            }
        });

        await WithUnitOfWorkAsync(async () =>
        {
            var first = await _inbox.GetWaitingEventsAsync(1);
            first.Single().Id.ShouldBe(pendingOld.Id);

            var waiting = await _inbox.GetWaitingEventsAsync(10);
            waiting.Select(x => x.Id).ShouldBe(new[] { pendingOld.Id, pendingDue.Id });

            var filtered = await _inbox.GetWaitingEventsAsync(
                10,
                x => x.EventName == "pending-due"
            );
            filtered.Single().Id.ShouldBe(pendingDue.Id);

            await _inbox.DeleteOldEventsAsync();
        });

        using var client = CreateIndependentClient();
        var remainingIds = (await client.Queryable<IncomingEventRecord>().ToListAsync())
            .Select(x => x.Id)
            .ToArray();
        remainingIds.Length.ShouldBe(4);
        remainingIds.ShouldContain(pendingOld.Id);
        remainingIds.ShouldContain(pendingDue.Id);
        remainingIds.ShouldContain(pendingFuture.Id);
        remainingIds.ShouldContain(processedRecent.Id);
        remainingIds.ShouldNotContain(processedOld.Id);
        remainingIds.ShouldNotContain(discardedOld.Id);
    }

    private static OutgoingEventInfo CreateOutgoing(string eventName, DateTime creationTime)
    {
        return new OutgoingEventInfo(
            Guid.NewGuid(),
            eventName,
            Encoding.UTF8.GetBytes(eventName),
            creationTime
        );
    }

    private static IncomingEventInfo CreateIncoming(
        string eventName,
        DateTime creationTime,
        IncomingEventStatus status = IncomingEventStatus.Pending,
        DateTime? handledTime = null,
        DateTime? nextRetryTime = null
    )
    {
        return new IncomingEventInfo(
            Guid.NewGuid(),
            "message-" + eventName,
            eventName,
            Encoding.UTF8.GetBytes(eventName),
            creationTime,
            status,
            handledTime,
            retryCount: 0,
            nextRetryTime
        );
    }
}
