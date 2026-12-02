namespace PulseChat.Api.Data.Entities;

public sealed class ChatMessage
{
    public long Id { get; set; }
    public int RoomId { get; set; }
    public Room Room { get; set; } = null!;

    public required string Author { get; set; }
    public required string Text { get; set; }
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
}