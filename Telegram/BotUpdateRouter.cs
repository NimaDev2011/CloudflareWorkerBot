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
                        session.CurrentStep = ConversationStep.AuthChoice;
                        session.LastActivity = DateTime.UtcNow;
                        await bot.SendMessage(chatId,
                            "<b>Welcome to CloudflareWorkerBot!</b>\n\n" +
                            "This bot deploys a Cloudflare Worker to your account.\n\n" +
                            "<b>You need a free Cloudflare account.</b> If you don't have one:\n" +
                            "Go to <code>https://dash.cloudflare.com/sign-up</code>\n\n" +
                            "<b>How would you like to authenticate?</b>\n\n" +
                            "<b>1 - Global API Key</b> (easier)\n" +
                            "Just one value to copy. Go to:\n" +
                            "<code>dash.cloudflare.com/profile/api-tokens</code>\n" +
                            "Scroll down to <b>API Keys</b> > click <b>View</b> next to Global API Key\n\n" +
                            "<b>2 - API Token</b> (more secure)\n" +
                            "Requires creating a token with specific permissions.\n\n" +
                            "Send <b>1</b> or <b>2</b>:",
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
            This bot deploys a Cloudflare Worker to your account with:
              - A Worker with admin panel and health check
              - A KV namespace for storage
              - A secure ADMIN password

            <b>Commands:</b>
              /start  - Deploy a new Worker
              /status - Check your progress
              /help   - Show this message
              /cancel - Cancel current session

            <b>What you need:</b>

            1. A free Cloudflare account:
               <code>https://dash.cloudflare.com/sign-up</code>

            2. Authentication (choose one):

            <b>Option A: Global API Key (easier)</b>
            1. Go to <code>dash.cloudflare.com/profile/api-tokens</code>
            2. Scroll to <b>API Keys</b> section
            3. Click <b>View</b> next to Global API Key
            4. Enter your password to reveal it
            5. Copy the key

            <b>Option B: API Token (more secure)</b>
            1. Go to <code>dash.cloudflare.com/profile/api-tokens</code>
            2. Click <b>Create Token</b>
            3. Click <b>Get started</b> next to Custom token
            4. Under Token name, enter anything (e.g. "worker-bot")
            5. Under Permissions, add:
               - Account > Workers Scripts > <b>Edit</b>
               - Account > Workers KV Storage > <b>Edit</b>
            6. Under Account resources, select <b>All accounts</b>
            7. Click <b>Continue to summary</b> then <b>Create Token</b>
            8. Copy the token immediately (shown only once!)

            3. Your Account ID:
               Go to <code>dash.cloudflare.com</code>
               Your Account ID is in the right sidebar under <b>Account Details</b>

            Send /start to begin deployment.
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
