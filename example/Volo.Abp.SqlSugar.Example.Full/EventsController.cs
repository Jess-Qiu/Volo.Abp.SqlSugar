using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Full;

[ApiController]
[Route("api/events")]
public class EventsController : ControllerBase
{
    private readonly WarehouseEventLog _eventLog;

    public EventsController(WarehouseEventLog eventLog)
    {
        _eventLog = eventLog;
    }

    [HttpGet]
    public IReadOnlyList<string> Get()
    {
        return _eventLog.Entries;
    }
}
