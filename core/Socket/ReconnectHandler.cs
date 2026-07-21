using Wap.Types;

namespace Wap.Socket;

public class ReconnectHandler
{
    private readonly Func<Task> _connectFunc;
    private readonly SocketConfig _config;
    private readonly WapEventEmitter _events;
    private int _retryCount;
    private int _isReconnecting;

    public int MaxRetries { get; set; } = 10;
    public int BaseDelayMs { get; set; } = 1000;
    public int MaxDelayMs { get; set; } = 60_000;

    public ReconnectHandler(Func<Task> connectFunc, SocketConfig config, WapEventEmitter events)
    {
        _connectFunc = connectFunc;
        _config = config;
        _events = events;
    }

    public void HandleDisconnect(ConnectionUpdate update)
    {
        if (update.Connection != ConnectionState.Close) return;
        if (!ShouldReconnect(update.DisconnectReason)) return;

        _ = TryReconnect();
    }

    public void Reset()
    {
        _retryCount = 0;
        Interlocked.Exchange(ref _isReconnecting, 0);
    }

    private async Task TryReconnect()
    {
        if (Interlocked.CompareExchange(ref _isReconnecting, 1, 0) != 0) return;

        while (_retryCount < MaxRetries)
        {
            _retryCount++;
            var delay = CalculateBackoff();

            _events.Emit("connection.update", new ConnectionUpdate
            {
                Connection = ConnectionState.Connecting
            });

            await Task.Delay(delay);

            try
            {
                await _connectFunc();
                _retryCount = 0;
                Interlocked.Exchange(ref _isReconnecting, 0);
                return;
            }
            catch
            {
                if (_retryCount >= MaxRetries)
                {
                    _events.Emit("connection.update", new ConnectionUpdate
                    {
                        Connection = ConnectionState.Close,
                        DisconnectReason = DisconnectReason.ConnectionLost
                    });
                    break;
                }
            }
        }

        Interlocked.Exchange(ref _isReconnecting, 0);
    }

    private int CalculateBackoff()
    {
        var delay = BaseDelayMs * (1 << Math.Min(_retryCount - 1, 10));
        var jitter = Random.Shared.Next(0, delay / 4);
        return Math.Min(delay + jitter, MaxDelayMs);
    }

    private static bool ShouldReconnect(DisconnectReason? reason) =>
        reason is not (DisconnectReason.LoggedOut or DisconnectReason.Forbidden);
}
