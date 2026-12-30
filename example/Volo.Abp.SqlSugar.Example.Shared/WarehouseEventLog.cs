using System.Collections.Generic;
using Volo.Abp.DependencyInjection;

namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 进程内事件日志：Full 示例用它把领域事件/实体事件展示到 HTTP 端点上。
/// </summary>
public class WarehouseEventLog : ISingletonDependency
{
    private readonly List<string> _entries = new();
    private readonly object _syncRoot = new();

    public void Add(string entry)
    {
        lock (_syncRoot)
        {
            _entries.Add(entry);
        }
    }

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_syncRoot)
            {
                return _entries.ToArray();
            }
        }
    }
}
