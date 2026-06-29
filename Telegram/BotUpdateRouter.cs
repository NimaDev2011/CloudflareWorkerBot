using CloudflareWorkerBot.State;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace CloudflareWorkerBot.Telegram;

public sealed class BotUpdateRouter
{
    private readonly UserSessionManager _sessionManager;
    private readonly ConversationHandler _conversationHandler;
    private readonly ILogger<BotUpdateRouter> _logger;

    public BotUpdateRouter(
        UserSessionManager sessionManager,
        ConversationHandler conversationHandler,
        ILogger<BotUpdateRouter> logger)
    {
        _sessionManager = sessionManager;
        _conversationHandler = conversationHandler;
        _logger = logger;
    }

    public async Task HandleAsync(ITelegramBotClient bot, Update update, CancellationToken ct)
    {
        try
        {
            var message = update.Message;
            if (message?.Text is null) return;

            var text = message.Text.Trim();
            var chatId = message.Chat.Id;
            var userId = message.From?.Id ?? 0;

            if (text.StartsWith("/"))
            {
                var command = text.Split(' ')[0].ToLowerInvariant();

                switch (command)
                {
                    case "/start":
                        _sessionManager.ResetSession(userId);
                        var session = _sessionManager.GetOrCreateSession(userId);
                        session.CurrentStep = ConversationStep.ApiToken;
                        session.LastActivity = DateTime.UtcNow;
                        await bot.SendMessage(chatId,
                            "<b>Welcome to CloudflareWorkerBot!</b>\n\n" +
                            "This bot deploys a Cloudflare Worker with a secure admin panel and KV storage.\n\n" +
                            "<b>Before we start, you need a Cloudflare account and an API token.</b>\n\n" +
                            "<b>Step 1: Create a Cloudflare account</b>\n" +
                            "1. Go to <code>https://dash.cloudflare.com/sign-up</code>\n" +
                            "2. Enter your email and create a password\n" +
                            "3. Verify your email\n" +
                            "4. You now have a free Cloudflare account\n\n" +
                            "<b>Step 2: Create an API Token</b>\n" +
                            "1. Go to <code>https://dash.cloudflare.com/profile/api-tokens</code>\n" +
                            "2. Click <b>Create Token</b>\n" +
                            "3. Under <b>Permissions</b>, add these:\n" +
                            "   - Account > Workers Scripts > <b>Edit</b>\n" +
                            "   - Account > Workers KV Storage > <b>Edit</b>\n" +
                            "   - Account > Workers Secrets > <b>Edit</b>\n" +
                            "4. Under <b>Account Resources</b>, select <b>All accounts</b>\n" +
                            "5. Under <b>Zone Resources</b>, select <b>All zones</b>\n" +
                            "6. Click <b>Continue to summary</b>\n" +
                            "7. Click <b>Create Token</b>\n" +
                            "8. <b>Copy the token immediately</b> - you will only see it once\n\n" +
                            "<b>Step 3: Find your Account ID</b>\n" +
                            "1. Go to <code>https://dash.cloudflare.com</code>\n" +
                            "2. On the right sidebar, you will see <b>Account ID</b>\n" +
                            "3. Copy it\n\n" +
                            "<b>Now send me your API Token:</b>",
                            parseMode: ParseMode.Html, cancellationToken: ct);
                        return;

                    case "/help":
                        await HandleHelpAsync(bot, chatId, ct);
                        return;

                    case "/cancel":
                    case "/reset":
                        _sessionManager.ResetSession(userId);
                        await bot.SendMessage(chatId,
                            "<b>Session cancelled.</b>\n\nSend /start to begin again.",
                            parseMode: ParseMode.Html, cancellationToken: ct);
                        return;

                    case "/status":
                        await HandleStatusAsync(bot, chatId, userId, ct);
                        return;

                    default:
                        await bot.SendMessage(chatId,
                            "<b>Unknown command.</b>\n\nSend /help to see available commands.",
                            parseMode: ParseMode.Html, cancellationToken: ct);
                        return;
                }
            }

            if (_sessionManager.TryGetSession(userId, out var userSession) &&
                userSession.CurrentStep is not ConversationStep.Start and not ConversationStep.Done and not ConversationStep.Error)
            {
                await _conversationHandler.HandleAsync(bot, chatId, userId, text, ct);
            }
            else
            {
                await bot.SendMessage(chatId,
                    "Send /start to deploy a Cloudflare Worker, or /help for instructions.",
                    cancellationToken: ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling update {UpdateId}", update.Id);
        }
    }

    private async Task HandleHelpAsync(ITelegramBotClient bot, long chatId, CancellationToken ct)
    {
        const string helpMessage = """
            <b>CloudflareWorkerBot - Help</b>

            <b>What does this bot do?</b>
            This bot deploys a Cloudflare Worker to your account. It creates:
              1. A Worker with a main route, an /admin route, and a /health route
              2. A KV namespace for storage
              3. A secure ADMIN environment variable
              4. Binds the KV namespace to the Worker

            <b>Commands:</b>
              /start  - Deploy a new Worker (guided setup)
              /status - Check your current progress
              /help   - Show this message
              /cancel - Cancel current session
              /reset  - Same as /cancel

            <b>What you need before starting:</b>

            1. A Cloudflare account (free):
               Go to <code>https://dash.cloudflare.com/sign-up</code>

            2. An API Token:
               Go to <code>https://dash.cloudflare.com/profile/api-tokens</code>
               Click <b>Create Token</b>
               Under Permissions, add:
               - Account > Workers Scripts > <b>Edit</b>
               - Account > Workers KV Storage > <b>Edit</b>
               - Account > Workers Secrets > <b>Edit</b>
               Set Account Resources to <b>All accounts</b>
               Set Zone Resources to <b>All zones</b>
               Click <b>Create Token</b> and copy it

            3. Your Account ID:
               Go to <code>https://dash.cloudflare.com</code>
               Copy the Account ID from the right sidebar

            <b>The 5 steps after /start:</b>
              1. Paste your API Token
              2. Paste your Account ID
              3. Choose a Worker name (lowercase, hyphens, 3-63 chars)
              4. Enter an Admin secret value
              5. Enter a KV namespace name

            The bot then deploys everything automatically and gives you the Worker URL.
            """;

        await bot.SendMessage(chatId, helpMessage,
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleStatusAsync(ITelegramBotClient bot, long chatId, long userId, CancellationToken ct)
    {
        if (!_sessionManager.TryGetSession(userId, out var session))
        {
            await bot.SendMessage(chatId,
                "<b>No active session.</b>\n\nSend /start to begin.",
                parseMode: ParseMode.Html, cancellationToken: ct);
            return;
        }

        await bot.SendMessage(chatId,
            $"<b>Session Status</b>\n\n" +
            $"Step: <b>{session.CurrentStep}</b>\n" +
            $"API Token: {(session.ApiToken is not null ? "\u2713" : "\u2717")}\n" +
            $"Account ID: {(session.AccountId is not null ? "\u2713" : "\u2717")}\n" +
            $"Worker Name: {(session.WorkerName is not null ? "\u2713" : "\u2717")}\n" +
            $"Admin Secret: {(session.AdminSecret is not null ? "\u2713" : "\u2717")}\n" +
            $"KV Name: {(session.KvName is not null ? "\u2713" : "\u2717")}\n\n" +
            $"Last activity: {session.LastActivity:HH:mm:ss} UTC",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }
}
