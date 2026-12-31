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
/// 模块已关闭后台自动发送与处理，可在此手动观察 Outbox 写入/查询/删除及 Inbox 入队/去重检查/标记已处理。
/// </summary>
[ApiController]
[Route("api/eventbox")]
public class EventBoxController : ControllerBase
{
    private readonly SqlSugarDbContextEventOutbox<WarehouseDbContext> _outbox;
    private readonly SqlSugarDbContextEventInbox<WarehouseDbContext> _inbox;
    private readonly IClock _clock;

    /// <summary>
    /// 初始化事件盒演示控制器。
    /// </summary>
    /// <param name="outbox">基于 SqlSugar 的 Outbox 存储实现。</param>
    /// <param name="inbox">基于 SqlSugar 的 Inbox 存储实现。</param>
    /// <param name="clock">ABP 时钟抽象，用于生成入盒时间戳。</param>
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

    /// <summary>
    /// 向 Outbox 写入一条待发送事件记录，演示消息随业务表落入同一数据库。
    /// </summary>
    /// <param name="request">包含事件名称与事件负载文本的请求。</param>
    /// <returns>异步任务，完成后返回已入队的 Outbox 事件信息。</returns>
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

    /// <summary>
    /// 查询 Outbox 中处于等待发送状态的事件列表。
    /// </summary>
    /// <param name="maxCount">最大返回条数，服务端会限制在 1 到 1000 之间。</param>
    /// <returns>异步任务，完成后返回等待中的 Outbox 事件列表。</returns>
    [HttpGet("outbox")]
    public Task<List<OutgoingEventInfo>> GetOutbox([FromQuery] int maxCount = 10)
    {
        return _outbox.GetWaitingEventsAsync(Math.Clamp(maxCount, 1, 1000));
    }

    /// <summary>
    /// 从 Outbox 中按主键删除指定事件记录（模拟发送成功后的清理动作）。
    /// </summary>
    /// <param name="id">Outbox 事件记录主键 GUID。</param>
    /// <returns>异步任务，完成后返回 204 无内容响应。</returns>
    [HttpDelete("outbox/{id:guid}")]
    public async Task<IActionResult> DeleteOutbox(Guid id)
    {
        await _outbox.DeleteAsync(id);
        return NoContent();
    }

    /// <summary>
    /// 向 Inbox 写入一条待处理事件记录，用于模拟接收方收到分布式事件。
    /// </summary>
    /// <param name="request">包含消息 ID、事件名称与事件负载文本的请求。</param>
    /// <returns>异步任务，完成后返回已入队的 Inbox 事件信息。</returns>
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

    /// <summary>
    /// 按消息 ID 检查 Inbox 是否已存在该事件，用于演示幂等去重判断。
    /// </summary>
    /// <param name="messageId">外部消息唯一标识。</param>
    /// <returns>异步任务，完成后返回是否已存在。</returns>
    [HttpGet("inbox/exists/{messageId}")]
    public Task<bool> InboxExists(string messageId)
    {
        return _inbox.ExistsByMessageIdAsync(messageId);
    }

    /// <summary>
    /// 将指定 Inbox 事件标记为已处理，并返回其是否仍在待处理列表中。
    /// </summary>
    /// <param name="id">Inbox 事件记录主键 GUID。</param>
    /// <returns>异步任务，完成后返回处理状态与待处理队列检查结果的 JSON。</returns>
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

/// <summary>
/// Outbox 入队请求体。
/// </summary>
/// <param name="EventName">事件名称。</param>
/// <param name="EventData">事件负载文本（以 UTF-8 编码入库）。</param>
public record OutgoingEventRequest(string EventName, string EventData);

/// <summary>
/// Inbox 入队请求体。
/// </summary>
/// <param name="MessageId">外部消息唯一标识，用于幂等去重。</param>
/// <param name="EventName">事件名称。</param>
/// <param name="EventData">事件负载文本（以 UTF-8 编码入库）。</param>
public record IncomingEventRequest(string MessageId, string EventName, string EventData);
