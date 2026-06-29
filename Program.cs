using CloudflareWorkerBot.Cloudflare;
using CloudflareWorkerBot.State;
using CloudflareWorkerBot.Telegram;
using Serilog;
using Telegram.Bot;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseUrls("http://0.0.0.0:" + (Environment.GetEnvironmentVariable("PORT") ?? "5000"));

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .CreateLogger();

builder.Host.UseSerilog();

builder.Services.Configure<TelegramSettings>(builder.Configuration.GetSection("Telegram"));

builder.Services.AddSingleton<UserSessionManager>();
builder.Services.AddHttpClient<CloudflareApiService>(client =>
{
    client.BaseAddress = new Uri("https://api.cloudflare.com");
});
builder.Services.AddSingleton<ConversationHandler>();
builder.Services.AddSingleton<BotUpdateRouter>();

builder.Services.AddSingleton<ITelegramBotClient>(sp =>
{
    var token = builder.Configuration["Telegram:BotToken"]
        ?? throw new InvalidOperationException("Telegram:BotToken is not configured.");
    return new TelegramBotClient(token);
});

var app = builder.Build();

app.UseSerilogRequestLogging();

var botClient = app.Services.GetRequiredService<ITelegramBotClient>();

var cts = new CancellationTokenSource();

_ = Task.Run(async () =>
{
    var me = await botClient.GetMe(cts.Token);
    Log.Information("Bot started as @{Username}", me.Username);

    var offset = 0;
    while (!cts.Token.IsCancellationRequested)
    {
        try
        {
            var updates = await botClient.GetUpdates(
                offset: offset,
                timeout: 30,
                cancellationToken: cts.Token);

            foreach (var update in updates)
            {
                offset = update.Id + 1;
                _ = Task.Run(async () =>
                {
                    using var scope = app.Services.CreateScope();
                    var router = scope.ServiceProvider.GetRequiredService<BotUpdateRouter>();
                    var scopedBot = scope.ServiceProvider.GetRequiredService<ITelegramBotClient>();
                    await router.HandleAsync(scopedBot, update, cts.Token);
                });
            }
        }
        catch (OperationCanceledException)
        {
            break;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error in polling loop");
            await Task.Delay(5000, cts.Token);
        }
    }
});

app.Lifetime.ApplicationStopping.Register(() =>
{
    cts.Cancel();
    Log.Information("Bot shutting down...");
});

app.Map("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

app.Run();

public sealed class TelegramSettings
{
    public required string BotToken { get; init; }
}
