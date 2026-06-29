using CloudflareWorkerBot.Cloudflare;
using CloudflareWorkerBot.State;
using CloudflareWorkerBot.Templates;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;

namespace CloudflareWorkerBot.Telegram;

public sealed class ConversationHandler
{
    private readonly UserSessionManager _sessionManager;
    private readonly CloudflareApiService _cloudflareApi;
    private readonly ILogger<ConversationHandler> _logger;

    public ConversationHandler(
        UserSessionManager sessionManager,
        CloudflareApiService cloudflareApi,
        ILogger<ConversationHandler> logger)
    {
        _sessionManager = sessionManager;
        _cloudflareApi = cloudflareApi;
        _logger = logger;
    }

    public async Task HandleAsync(ITelegramBotClient bot, long chatId, long userId, string text, CancellationToken ct)
    {
        var session = _sessionManager.GetOrCreateSession(userId);
        session.LastActivity = DateTime.UtcNow;

        if (session.CurrentStep is ConversationStep.Deploying or ConversationStep.Done or ConversationStep.Error)
            return;

        try
        {
            switch (session.CurrentStep)
            {
                case ConversationStep.ApiToken:
                    await HandleApiTokenStep(bot, chatId, session, text, ct);
                    break;
                case ConversationStep.AccountId:
                    await HandleAccountIdStep(bot, chatId, session, text, ct);
                    break;
                case ConversationStep.WorkerName:
                    await HandleWorkerNameStep(bot, chatId, session, text, ct);
                    break;
                case ConversationStep.AdminSecret:
                    await HandleAdminSecretStep(bot, chatId, session, text, ct);
                    break;
                case ConversationStep.KvName:
                    await HandleKvNameStep(bot, chatId, session, text, ct);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in conversation for user {UserId}", userId);
            session.CurrentStep = ConversationStep.Error;
            await bot.SendMessage(chatId,
                $"<b>An error occurred:</b>\n<code>{EscapeHtml(ex.Message)}</code>\n\nSend /start to try again.",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    private async Task HandleApiTokenStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            await bot.SendMessage(chatId, "Please enter a valid API token.", cancellationToken: ct);
            return;
        }
        session.ApiToken = input;
        session.CurrentStep = ConversationStep.AccountId;
        await bot.SendMessage(chatId,
            "<b>API Token saved!</b>\n\nPlease enter your <b>Cloudflare Account ID</b>:",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleAccountIdStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            await bot.SendMessage(chatId, "Please enter a valid Account ID.", cancellationToken: ct);
            return;
        }
        session.AccountId = input;
        session.CurrentStep = ConversationStep.WorkerName;
        await bot.SendMessage(chatId,
            "<b>Account ID saved!</b>\n\nPlease enter a <b>Worker name</b> (lowercase letters, numbers, hyphens, 3-63 chars):",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleWorkerNameStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (!IsValidWorkerName(input))
        {
            await bot.SendMessage(chatId,
                "Invalid worker name. Use only lowercase letters, numbers, and hyphens (3-63 characters).",
                cancellationToken: ct);
            return;
        }
        session.WorkerName = input;
        session.CurrentStep = ConversationStep.AdminSecret;
        await bot.SendMessage(chatId,
            "<b>Worker name saved!</b>\n\nPlease enter an <b>Admin secret value</b> (stored as the ADMIN environment variable):",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleAdminSecretStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            await bot.SendMessage(chatId, "Please enter a valid Admin secret value.", cancellationToken: ct);
            return;
        }
        session.AdminSecret = input;
        session.CurrentStep = ConversationStep.KvName;
        await bot.SendMessage(chatId,
            "<b>Admin secret saved!</b>\n\nPlease enter a <b>KV namespace name</b>:",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleKvNameStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            await bot.SendMessage(chatId, "Please enter a valid KV namespace name.", cancellationToken: ct);
            return;
        }
        session.KvName = input;
        session.CurrentStep = ConversationStep.Deploying;
        await bot.SendMessage(chatId,
            "<b>All data collected!</b>\n\nStarting deployment pipeline...",
            parseMode: ParseMode.Html, cancellationToken: ct);
        await RunDeploymentAsync(bot, chatId, session, ct);
    }

    private async Task RunDeploymentAsync(ITelegramBotClient bot, long chatId, UserSession session, CancellationToken ct)
    {
        var completed = new List<string>();

        try
        {
            await bot.SendMessage(chatId,
                "<b>Step 1/4:</b> Deploying Worker script...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            var scriptContent = WorkerScript.GetScript();
            var metadataJson = WorkerScript.GetMetadataJson();

            await _cloudflareApi.DeployWorkerAsync(
                session.ApiToken!, session.AccountId!, session.WorkerName!,
                scriptContent, metadataJson, ct);

            completed.Add("Worker script deployed");

            await bot.SendMessage(chatId,
                "<b>Step 2/4:</b> Creating KV namespace...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            var kvId = await _cloudflareApi.CreateKvNamespaceAsync(
                session.ApiToken!, session.AccountId!, session.KvName!, ct);

            completed.Add($"KV namespace '{session.KvName}' created");

            await bot.SendMessage(chatId,
                "<b>Step 3/4:</b> Binding KV namespace to Worker...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            var boundMetadata = WorkerScript.GetMetadataJson(kvId);
            await _cloudflareApi.DeployWorkerAsync(
                session.ApiToken!, session.AccountId!, session.WorkerName!,
                scriptContent, boundMetadata, ct);

            completed.Add("KV namespace bound to Worker");

            await bot.SendMessage(chatId,
                "<b>Step 4/4:</b> Setting Admin secret...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            await _cloudflareApi.SetWorkerSecretAsync(
                session.ApiToken!, session.AccountId!, session.WorkerName!,
                "ADMIN", session.AdminSecret!, ct);

            completed.Add("Admin secret configured");

            var workerUrl = $"https://{session.WorkerName}.{session.AccountId}.workers.dev";
            var adminUrl = $"{workerUrl}/admin?key={session.AdminSecret}";

            var successMsg = $"""
                <b>Deployment Complete!</b>

                {string.Join("\n", completed.Select(s => $"  \u2713 {s}"))}

                <b>Your Worker URLs:</b>
                  Main:  <code>{workerUrl}</code>
                  Admin: <code>{adminUrl}</code>

                Send /start to deploy another Worker.
                """;

            await bot.SendMessage(chatId, successMsg,
                parseMode: ParseMode.Html, cancellationToken: ct);

            session.CurrentStep = ConversationStep.Done;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Deployment failed for user {UserId}", session.UserId);
            session.CurrentStep = ConversationStep.Error;

            var errorMsg = $"""
                <b>Deployment Failed</b>

                Completed steps:
                {string.Join("\n", completed.Select(s => $"  \u2713 {s}"))}

                <b>Error:</b>
                <code>{EscapeHtml(ex.Message)}</code>

                Send /start to try again.
                """;

            await bot.SendMessage(chatId, errorMsg,
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    private static bool IsValidWorkerName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length < 3 || name.Length > 63)
            return false;
        return name.All(c => char.IsLower(c) || char.IsDigit(c) || c == '-');
    }

    private static string EscapeHtml(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
