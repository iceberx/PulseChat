using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PulseChat.Api.Auth;
using PulseChat.Api.Data;
using PulseChat.Api.Data.Entities;
using PulseChat.Api.Endpoints;
using PulseChat.Api.Hubs;
using PulseChat.Api.Services;
using StackExchange.Redis;

LoadDotEnvIfExists();

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
                       ?? (builder.Environment.IsEnvironment("Testing")
                           ? "DataSource=:memory:"
                           : throw new InvalidOperationException("Connection string 'Default' is not configured."));

var jwtKey = builder.Configuration["Jwt:Key"]
             ?? (builder.Environment.IsEnvironment("Testing")
                 ? "test-secret-key-for-integration-tests-32chars"
                 : throw new InvalidOperationException("Jwt:Key is not configured."));
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "PulseChat.Api";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "PulseChat.Client";

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

var redisConnectionString = builder.Configuration["Redis:ConnectionString"];
if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    var redisOptions = ConfigurationOptions.Parse(redisConnectionString);
    redisOptions.AbortOnConnectFail = false;
    var redisMultiplexer = ConnectionMultiplexer.Connect(redisOptions);
    builder.Services.AddSingleton<IConnectionMultiplexer>(redisMultiplexer);
}

builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<RoomPresenceService>();
builder.Services.AddSingleton<RateLimitHubFilter>();

var signalRBuilder = builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    signalRBuilder.AddStackExchangeRedis(redisConnectionString, options =>
    {
        options.Configuration.ChannelPrefix = RedisChannel.Literal("PulseChat");
    });
}

builder.Services.AddSingleton<IConfigureOptions<HubOptions<ChatHub>>>(sp =>
{
    var filter = sp.GetRequiredService<RateLimitHubFilter>();
    return new ConfigureNamedOptions<HubOptions<ChatHub>>(null, opts => opts.AddFilter(filter));
});

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;

                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/chat"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    if (app.Environment.IsEnvironment("Testing"))
    {
        await db.Database.EnsureCreatedAsync();
    }
    else
    {
        await db.Database.MigrateAsync();
    }

    if (!await db.Rooms.AnyAsync())
    {
        db.Rooms.AddRange(
            new Room { Slug = "general", Title = "Общий чат" },
            new Room { Slug = "dotnet", Title = ".NET и разработка" }
        );
        await db.SaveChangesAsync();
    }
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapRoomEndpoints();
app.MapHub<ChatHub>("/hubs/chat");

app.Run();

static void LoadDotEnvIfExists(string fileName = ".env")
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());

    string? envPath = null;
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, fileName);
        if (File.Exists(candidate))
        {
            envPath = candidate;
            break;
        }
        dir = dir.Parent;
    }

    if (envPath is null)
        return;

    foreach (var rawLine in File.ReadAllLines(envPath))
    {
        var line = rawLine.Trim();
        if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
            continue;

        var separatorIndex = line.IndexOf('=');
        if (separatorIndex <= 0)
            continue;

        var key = line[..separatorIndex].Trim();
        var value = line[(separatorIndex + 1)..].Trim();

        if (value.Length >= 2 &&
            ((value.StartsWith('"') && value.EndsWith('"')) ||
             (value.StartsWith('\'') && value.EndsWith('\''))))
        {
            value = value[1..^1];
        }

        if (!string.IsNullOrEmpty(key) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            Environment.SetEnvironmentVariable(key, value);
    }
}

// Нужно для WebApplicationFactory в интеграционных тестах
public partial class Program;