using System.Collections.Concurrent;
using System.Text.Json;
using StackExchange.Redis;

namespace PulseChat.Api.Services;

public sealed record PresenceEntry(string RoomSlug, string UserName);

public sealed class RoomPresenceService
{
    private static readonly TimeSpan ConnectionTtl = TimeSpan.FromHours(24);

    private readonly IDatabase? _redis;
    private readonly ConcurrentDictionary<string, PresenceEntry> _localConnections = new();

    public RoomPresenceService(IConnectionMultiplexer? multiplexer = null)
    {
        _redis = multiplexer?.GetDatabase();
    }

    private static string ConnKey(string connectionId) => $"pulsechat:conn:{connectionId}";
    private static string RoomKey(string roomSlug) => $"pulsechat:room:{roomSlug}:conns";

    public async Task AddOrUpdateAsync(string connectionId, string roomSlug, string userName)
    {
        var entry = new PresenceEntry(roomSlug, userName);
        _localConnections[connectionId] = entry;

        if (_redis is null)
            return;

        var connKey = ConnKey(connectionId);
        var roomKey = RoomKey(roomSlug);

        // Если соединение переключилось из другой комнаты — удаляем старую запись
        var existingJson = await _redis.StringGetAsync(connKey);
        if (existingJson.HasValue)
        {
            var prev = JsonSerializer.Deserialize<PresenceEntry>((string)existingJson!);
            if (prev is not null && !string.Equals(prev.RoomSlug, roomSlug, StringComparison.OrdinalIgnoreCase))
            {
                await _redis.HashDeleteAsync(RoomKey(prev.RoomSlug), connectionId);
            }
        }

        await _redis.StringSetAsync(connKey, JsonSerializer.Serialize(entry), ConnectionTtl);
        await _redis.HashSetAsync(roomKey, connectionId, userName);
        await _redis.KeyExpireAsync(roomKey, ConnectionTtl);
    }

    public async Task<PresenceEntry?> RemoveAsync(string connectionId)
    {
        _localConnections.TryRemove(connectionId, out var localEntry);

        if (_redis is null)
            return localEntry;

        var connKey = ConnKey(connectionId);
        var existingJson = await _redis.StringGetAsync(connKey);
        if (!existingJson.HasValue)
            return localEntry;

        var entry = JsonSerializer.Deserialize<PresenceEntry>((string)existingJson!);
        if (entry is not null)
        {
            await _redis.HashDeleteAsync(RoomKey(entry.RoomSlug), connectionId);
        }

        await _redis.KeyDeleteAsync(connKey);
        return entry ?? localEntry;
    }

    public async Task<IReadOnlyList<string>> GetUsersInRoomAsync(string roomSlug)
    {
        if (_redis is null)
        {
            return _localConnections.Values
                .Where(x => string.Equals(x.RoomSlug, roomSlug, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.UserName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x)
                .ToArray();
        }

        var entries = await _redis.HashGetAllAsync(RoomKey(roomSlug));
        return entries
            .Select(e => e.Value.ToString())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name)
            .ToArray();
    }
}