namespace Wap.Types;

public class WapEventEmitter
{
    private readonly Dictionary<string, List<Delegate>> _handlers = new();

    public void On<T>(string eventName, Action<T> handler)
    {
        if (!_handlers.ContainsKey(eventName))
            _handlers[eventName] = [];

        _handlers[eventName].Add(handler);
    }

    public void Off<T>(string eventName, Action<T> handler)
    {
        if (_handlers.TryGetValue(eventName, out var list))
            list.Remove(handler);
    }

    public void Emit<T>(string eventName, T data)
    {
        if (!_handlers.TryGetValue(eventName, out var list))
            return;

        foreach (var handler in list.ToArray())
        {
            if (handler is Action<T> typed)
                typed(data);
        }
    }

    public void RemoveAll(string eventName) =>
        _handlers.Remove(eventName);

    public void RemoveAll() =>
        _handlers.Clear();
}
