using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using StackExchange.Redis;

namespace PulseChat.Api.Hubs;

public sealed class RateLimitHubFilter(IConnectionMultiplexer? multiplexer = null) : IHubFilter
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private const int MaxMessagesPerWindow = 5;

    private readonly IDatabase? _redis = multiplexer?.GetDatabase();
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _localTimestamps = new();

    private static string RateKey(string connectionId) => $"pulsechat:ratelimit:{connectionId}";

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (string.Equals(invocationContext.HubMethodName, nameof(ChatHub.SendMessage), StringComparison.Ordinal))
        {
            var connectionId = invocationContext.Context.ConnectionId;
            var now = DateTimeOffset.UtcNow;

            var allowed = _redis is null
                ? CheckLocal(connectionId, now)
                : await CheckRedisAsync(connectionId, now);

            if (!allowed)
                throw new HubException("Слишком много сообщений. Подождите пару секунд.");
        }

        return await next(invocationContext);
    }

    public async Task OnDisconnectedAsync(
        HubLifetimeContext context,
        Func<HubLifetimeContext, Exception?, Task> next,
        Exception? exception)
    {
        _localTimestamps.TryRemove(context.Context.ConnectionId, out _);

        if (_redis is not null)
        {
            await _redis.KeyDeleteAsync(RateKey(context.Context.ConnectionId));
        }

        await next(context, exception);
    }

    private bool CheckLocal(string connectionId, DateTimeOffset now)
    {
        var queue = _localTimestamps.GetOrAdd(connectionId, _ => new Queue<DateTimeOffset>());

        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() > Window)
                queue.Dequeue();

            if (queue.Count >= MaxMessagesPerWindow)
                return false;

            queue.Enqueue(now);
            return true;
        }
    }

    private async Task<bool> CheckRedisAsync(string connectionId, DateTimeOffset now)
    {
        var key = RateKey(connectionId);
        var windowStartMs = now.Subtract(Window).ToUnixTimeMilliseconds();
        var nowMs = now.ToUnixTimeMilliseconds();

        await _redis!.SortedSetRemoveRangeByScoreAsync(key, double.NegativeInfinity, windowStartMs);
        var currentCount = await _redis.SortedSetLengthAsync(key);

        if (currentCount >= MaxMessagesPerWindow)
            return false;

        var member = $"{nowMs}:{Guid.NewGuid():N}";
        await _redis.SortedSetAddAsync(key, member, nowMs);
        await _redis.KeyExpireAsync(key, Window + TimeSpan.FromSeconds(5));
        return true;
    }
}