namespace PulseChat.Api.Data.Entities;

public sealed class Room
{
    public int Id { get; set; }
    public required string Slug { get; set; }
    public required string Title { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ChatMessage> Messages { get; set; } = [];
}