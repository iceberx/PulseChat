using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using PulseChat.Api.Data;
using PulseChat.Api.Endpoints;
using PulseChat.Api.Hubs;

namespace PulseChat.Tests;

public sealed class ChatHubTests(CustomWebApplicationFactory factory)
    : IClassFixture<CustomWebApplicationFactory>
{
    private static async Task<string> GetTokenAsync(HttpClient client, string userName)
    {
        var response = await client.PostAsJsonAsync("/api/auth/token", new TokenRequest(userName));
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<TokenResponse>();
        return payload?.Token ?? throw new InvalidOperationException("Token was not returned.");
    }

    [Fact]
    public async Task SendMessage_DeliversToOtherClientInRoom_AndPersistsInDatabase()
    {
        using var client = factory.CreateClient();
        var baseAddress = factory.Server.BaseAddress;

        var aliceToken = await GetTokenAsync(client, "Alice");
        var bobToken = await GetTokenAsync(client, "Bob");

        var sender = new HubConnectionBuilder()
            .WithUrl(new Uri(baseAddress, "/hubs/chat"), opts =>
            {
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                opts.AccessTokenProvider = () => Task.FromResult<string?>(aliceToken);
            })
            .Build();

        var receiver = new HubConnectionBuilder()
            .WithUrl(new Uri(baseAddress, "/hubs/chat"), opts =>
            {
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                opts.AccessTokenProvider = () => Task.FromResult<string?>(bobToken);
            })
            .Build();

        var receivedTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.On<MessageDto>("ReceiveMessage", msg => receivedTcs.TrySetResult(msg));

        await sender.StartAsync();
        await receiver.StartAsync();

        await sender.InvokeAsync("JoinRoom", "general");
        await receiver.InvokeAsync("JoinRoom", "general");

        await sender.InvokeAsync("SendMessage", "general", "Привет из теста!");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var received = await receivedTcs.Task.WaitAsync(cts.Token);

        Assert.Equal("general", received.RoomSlug);
        Assert.Equal("Alice", received.Author);
        Assert.Equal("Привет из теста!", received.Text);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Contains(db.Messages, m => m.Text == "Привет из теста!" && m.Author == "Alice");

        await sender.DisposeAsync();
        await receiver.DisposeAsync();
    }
}