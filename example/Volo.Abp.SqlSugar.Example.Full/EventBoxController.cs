using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.EventBus.Distributed;
using Volo.Abp.SqlSugar.DistributedEvents;
using Volo.Abp.SqlSugar.Example.Shared;
using Volo.Abp.Timing;

namespace Volo.Abp.SqlSugar.Example.Full;

/// <summary>
/// 直接调用事件盒存储原语的 API 演示，不代表真实分布式事件发布流程。
/// </summary>
[ApiController]
[Route("api/eventbox")]
public class EventBoxController : ControllerBase
{
    private readonly SqlSugarDbContextEventOutbox<WarehouseDbContext> _outbox;
    private readonly SqlSugarDbContextEventInbox<WarehouseDbContext> _inbox;
    private readonly IClock _clock;

    public EventBoxController(
        SqlSugarDbContextEventOutbox<WarehouseDbContext> outbox,
        SqlSugarDbContextEventInbox<WarehouseDbContext> inbox,
        IClock clock
    )
    {
        _outbox = outbox;
        _inbox = inbox;
        _clock = clock;
    }

    [HttpPost("outbox")]
    public async Task<ActionResult<OutgoingEventInfo>> EnqueueOutbox(
        [FromBody] OutgoingEventRequest request
    )
    {
        var eventInfo = new OutgoingEventInfo(
            Guid.NewGuid(),
            request.EventName,
            Encoding.UTF8.GetBytes(request.EventData),
            _clock.Now
        );

        await _outbox.EnqueueAsync(eventInfo);
        return Ok(eventInfo);
    }

    [HttpGet("outbox")]
    public Task<List<OutgoingEventInfo>> GetOutbox([FromQuery] int maxCount = 10)
    {
        return _outbox.GetWaitingEventsAsync(Math.Clamp(maxCount, 1, 1000));
    }

    [HttpDelete("outbox/{id:guid}")]
    public async Task<IActionResult> DeleteOutbox(Guid id)
    {
        await _outbox.DeleteAsync(id);
        return NoContent();
    }

    [HttpPost("inbox")]
    public async Task<ActionResult<IncomingEventInfo>> EnqueueInbox(
        [FromBody] IncomingEventRequest request
    )
    {
        var eventInfo = new IncomingEventInfo(
            Guid.NewGuid(),
            request.MessageId,
            request.EventName,
            Encoding.UTF8.GetBytes(request.EventData),
            _clock.Now
        );

        await _inbox.EnqueueAsync(eventInfo);
        return Ok(eventInfo);
    }

    [HttpGet("inbox/exists/{messageId}")]
    public Task<bool> InboxExists(string messageId)
    {
        return _inbox.ExistsByMessageIdAsync(messageId);
    }

    [HttpPost("inbox/{id:guid}/process")]
    public async Task<IActionResult> ProcessInbox(Guid id)
    {
        await _inbox.MarkAsProcessedAsync(id);
        var waiting = await _inbox.GetWaitingEventsAsync(1000);
        return Ok(
            new
            {
                id,
                status = IncomingEventStatus.Processed.ToString(),
                stillWaiting = waiting.Any(eventInfo => eventInfo.Id == id),
            }
        );
    }
}

public record OutgoingEventRequest(string EventName, string EventData);

public record IncomingEventRequest(string MessageId, string EventName, string EventData);
