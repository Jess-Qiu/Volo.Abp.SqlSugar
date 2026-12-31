using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Full;

/// <summary>
/// 事件日志查看接口：读取模块初始化时订阅本地事件所记录的内存日志，验证领域事件是否触发。
/// </summary>
[ApiController]
[Route("api/events")]
public class EventsController : ControllerBase
{
    private readonly WarehouseEventLog _eventLog;

    /// <summary>
    /// 初始化事件日志查询控制器。
    /// </summary>
    /// <param name="eventLog">单例内存事件日志，收集仓库创建、重命名与删除事件。</param>
    public EventsController(WarehouseEventLog eventLog)
    {
        _eventLog = eventLog;
    }

    /// <summary>
    /// 获取当前应用内已记录的仓库领域事件日志条目。
    /// </summary>
    /// <returns>按记录顺序排列的事件描述文本列表。</returns>
    [HttpGet]
    public IReadOnlyList<string> Get()
    {
        return _eventLog.Entries;
    }
}
