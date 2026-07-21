namespace Wap.Types;

public class WapEventEmitter
{
    private readonly Dictionary<string, List<Delegate>> _handlers = new();
    private readonly object _lock = new();

    public void On<T>(string eventName, Action<T> handler)
    {
        lock (_lock)
        {
            if (!_handlers.TryGetValue(eventName, out var list))
            {
                list = [];
                _handlers[eventName] = list;
            }

            list.Add(handler);
        }
    }

    public void Off<T>(string eventName, Action<T> handler)
    {
        lock (_lock)
        {
            if (_handlers.TryGetValue(eventName, out var list))
                list.Remove(handler);
        }
    }

    public void Emit<T>(string eventName, T data)
    {
        Delegate[] snapshot;
        lock (_lock)
        {
            if (!_handlers.TryGetValue(eventName, out var list))
                return;
            snapshot = [.. list];
        }

        foreach (var handler in snapshot)
        {
            if (handler is Action<T> typed)
                typed(data);
        }
    }

    public void RemoveAll(string eventName)
    {
        lock (_lock) _handlers.Remove(eventName);
    }

    public void RemoveAll()
    {
        lock (_lock) _handlers.Clear();
    }
}
