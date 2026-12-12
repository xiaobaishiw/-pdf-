namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 带容量上限的栈：超限时丢弃最旧元素。
/// 用于撤销快照等"每步一份副本"的长会话累积场景——无界增长会让内存与
/// GC 压力持续攀升（表现为"越写越卡"），上限把最旧的几步换出去。
/// </summary>
public sealed class BoundedStack<T>
{
    private readonly List<T> _items = new();
    private readonly int _capacity;

    public BoundedStack(int capacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 1.");
        }

        _capacity = capacity;
    }

    public int Count => _items.Count;

    public int Capacity => _capacity;

    public void Push(T item)
    {
        _items.Add(item);
        if (_items.Count > _capacity)
        {
            _items.RemoveAt(0);
        }
    }

    public T Pop()
    {
        var top = _items[^1];
        _items.RemoveAt(_items.Count - 1);
        return top;
    }

    public void Clear() => _items.Clear();

    /// <summary>只保留最近 keep 个元素（丢弃最旧），用于把非活跃状态的内存让出来。</summary>
    public void Trim(int keep)
    {
        if (keep < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(keep));
        }

        var excess = _items.Count - keep;
        if (excess > 0)
        {
            _items.RemoveRange(0, excess);
        }
    }
}
