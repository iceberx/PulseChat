using Microsoft.EntityFrameworkCore;
using PulseChat.Api.Data;
using PulseChat.Api.Data.Entities;
using PulseChat.Api.Hubs;

namespace PulseChat.Api.Endpoints;

public static class RoomEndpoints
{
    public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/rooms");

        group.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
        {
            var rooms = await db.Rooms
                .AsNoTracking()
                .OrderBy(r => r.Id)
                .Select(r => new RoomDto(r.Id, r.Slug, r.Title))
                .ToListAsync(ct);

            return Results.Ok(rooms);
        });

        group.MapPost("/", async (CreateRoomRequest req, AppDbContext db, CancellationToken ct) =>
        {
            var slug = req.Slug.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(slug) || string.IsNullOrWhiteSpace(req.Title))
                return Results.BadRequest("Slug и Title обязательны.");

            var exists = await db.Rooms.AnyAsync(r => r.Slug == slug, ct);
            if (exists)
                return Results.Conflict($"Комната '{slug}' уже существует.");

            var room = new Room { Slug = slug, Title = req.Title.Trim() };
            db.Rooms.Add(room);
            await db.SaveChangesAsync(ct);

            return Results.Created($"/api/rooms/{room.Slug}", new RoomDto(room.Id, room.Slug, room.Title));
        });

        group.MapGet("/{slug}/messages", async (
            string slug,
            int? limit,
            AppDbContext db,
            CancellationToken ct) =>
        {
            var normalizedSlug = slug.Trim().ToLowerInvariant();
            var take = Math.Clamp(limit ?? 50, 1, 200);

            var messages = await db.Messages
                .AsNoTracking()
                .Where(m => m.Room.Slug == normalizedSlug)
                .OrderByDescending(m => m.SentAt)
                .Take(take)
                .Select(m => new MessageDto(m.Id, normalizedSlug, m.Author, m.Text, m.SentAt))
                .ToListAsync(ct);

            messages.Reverse();
            return Results.Ok(messages);
        });

        return app;
    }
}

public sealed record RoomDto(int Id, string Slug, string Title);
public sealed record CreateRoomRequest(string Slug, string Title);