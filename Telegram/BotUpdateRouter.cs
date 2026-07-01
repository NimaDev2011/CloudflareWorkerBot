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
                            "This bot deploys a Cloudflare Worker to your account.\n\n" +
                            "<b>You need a free Cloudflare account.</b> If you don't have one:\n" +
                            "Go to <a href=\"https://dash.cloudflare.com/sign-up\">https://dash.cloudflare.com/sign-up</a>\n\n" +
                            "Open this link to create an API token with the right permissions pre-selected:\n\n" +
                            "<a href=\"https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=%5B%7B%22key%22%3A%22workers_scripts%22%2C%22type%22%3A%22edit%22%7D%2C%7B%22key%22%3A%22workers_kv_storage%22%2C%22type%22%3A%22edit%22%7D%5D&accountId=*&name=CloudflareWorkerBot-Token\">https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=%5B%7B%22key%22%3A%22workers_scripts%22%2C%22type%22%3A%22edit%22%7D%2C%7B%22key%22%3A%22workers_kv_storage%22%2C%22type%22%3A%22edit%22%7D%5D&accountId=*&name=CloudflareWorkerBot-Token</a>\n\n" +
                            "Just review the permissions and click <b>Create Token</b>.\n\n" +
                            "Send me the token (shown only once!):",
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
               <a href="https://dash.cloudflare.com/sign-up">https://dash.cloudflare.com/sign-up</a>

            2. An API Token:
               Open this link (permissions pre-selected):
               <a href="https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=%5B%7B%22key%22%3A%22workers_scripts%22%2C%22type%22%3A%22edit%22%7D%2C%7B%22key%22%3A%22workers_kv_storage%22%2C%22type%22%3A%22edit%22%7D%5D&accountId=*&name=CloudflareWorkerBot-Token">https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=...&amp;name=CloudflareWorkerBot-Token</a>
               Review the permissions and click <b>Create Token</b>.
               Copy the token immediately (shown only once!).

            Your Account ID is fetched automatically.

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
