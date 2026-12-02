using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PulseChat.Api.Data;
using PulseChat.Api.Data.Entities;
using PulseChat.Api.Services;

namespace PulseChat.Api.Hubs;

[Authorize]
public sealed class ChatHub(
    AppDbContext db,
    RoomPresenceService presence,
    ILogger<ChatHub> logger) : Hub
{
    private string CurrentUserName =>
        Context.User?.FindFirstValue(ClaimTypes.Name)
        ?? Context.User?.Identity?.Name
        ?? throw new HubException("Пользователь не аутентифицирован.");

    public async Task JoinRoom(string roomSlug)
    {
        var normalizedSlug = roomSlug.Trim().ToLowerInvariant();
        var userName = CurrentUserName;

        await Groups.AddToGroupAsync(Context.ConnectionId, normalizedSlug);
        // presence.AddOrUpdate(Context.ConnectionId, normalizedSlug, userName);
        await presence.AddOrUpdateAsync(Context.ConnectionId, normalizedSlug, userName);

        logger.LogInformation("User {User} ({ConnectionId}) joined room {Room}",
            userName, Context.ConnectionId, normalizedSlug);

        await Clients.OthersInGroup(normalizedSlug)
            .SendAsync("SystemNotice", $"{userName} вошёл в комнату");

        await BroadcastRoomUsersAsync(normalizedSlug);
    }

    public async Task LeaveRoom(string roomSlug)
    {
        var normalizedSlug = roomSlug.Trim().ToLowerInvariant();
        var userName = CurrentUserName;

        await Groups.RemoveFromGroupAsync(Context.ConnectionId, normalizedSlug);
        // presence.TryRemove(Context.ConnectionId, out _);
        await presence.RemoveAsync(Context.ConnectionId);

        await Clients.OthersInGroup(normalizedSlug)
            .SendAsync("SystemNotice", $"{userName} вышел из комнаты");

        await BroadcastRoomUsersAsync(normalizedSlug);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        // if (presence.TryRemove(Context.ConnectionId, out var entry) && entry is not null)
        // {
        //     await Clients.OthersInGroup(entry.RoomSlug)
        //         .SendAsync("SystemNotice", $"{entry.UserName} отключился");

        //     await BroadcastRoomUsersAsync(entry.RoomSlug);
        // }

        var entry = await presence.RemoveAsync(Context.ConnectionId);
        if (entry is not null)
        {
            await Clients.OthersInGroup(entry.RoomSlug)
                .SendAsync("SystemNotice", $"{entry.UserName} отключился");

            await BroadcastRoomUsersAsync(entry.RoomSlug);
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task SendMessage(string roomSlug, string text)
    {
        var cleanText = text.Trim();
        var normalizedSlug = roomSlug.Trim().ToLowerInvariant();
        var author = CurrentUserName;

        if (string.IsNullOrEmpty(cleanText))
            return;

        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Slug == normalizedSlug);
        if (room is null)
            throw new HubException($"Комната '{normalizedSlug}' не найдена.");

        var message = new ChatMessage
        {
            RoomId = room.Id,
            Author = author,
            Text = cleanText,
            SentAt = DateTimeOffset.UtcNow
        };

        db.Messages.Add(message);
        await db.SaveChangesAsync();

        var dto = new MessageDto(message.Id, normalizedSlug, message.Author, message.Text, message.SentAt);

        await Clients.Group(normalizedSlug).SendAsync("ReceiveMessage", dto);
    }

    public async Task Typing(string roomSlug)
    {
        var normalizedSlug = roomSlug.Trim().ToLowerInvariant();
        await Clients.OthersInGroup(normalizedSlug).SendAsync("UserTyping", CurrentUserName);
    }

    private async Task BroadcastRoomUsersAsync(string roomSlug)
    {
        var users = await presence.GetUsersInRoomAsync(roomSlug);
        await Clients.Group(roomSlug).SendAsync("RoomUsersUpdated", users);
    }
}

public sealed record MessageDto(
    long Id,
    string RoomSlug,
    string Author,
    string Text,
    DateTimeOffset SentAt);