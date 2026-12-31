using System.Collections.Generic;
using Volo.Abp.DependencyInjection;

namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 进程内事件日志：Full 示例用它把领域事件/实体事件展示到 HTTP 端点上。
/// </summary>
/// <remarks>
/// 通过 <c>ISingletonDependency</c> 注册为单例，被多个请求并发访问；内部使用锁保护列表读写，保证线程安全。
/// </remarks>
public class WarehouseEventLog : ISingletonDependency
{
    private readonly List<string> _entries = new();
    private readonly object _syncRoot = new();

    /// <summary>
    /// 追加一条事件日志文本。
    /// </summary>
    /// <param name="entry">要记录的日志内容。</param>
    public void Add(string entry)
    {
        // 单例跨请求共享，写入时必须加锁避免并发修改列表导致丢数据或异常。
        lock (_syncRoot)
        {
            _entries.Add(entry);
        }
    }

    /// <summary>
    /// 获取当前全部日志的只读快照。
    /// </summary>
    /// <value>按写入顺序排列的日志字符串数组副本。</value>
    public IReadOnlyList<string> Entries
    {
        get
        {
            // 在锁内复制为数组后返回，避免调用方在锁外读取时列表仍在被其他线程修改。
            lock (_syncRoot)
            {
                return _entries.ToArray();
            }
        }
    }
}
