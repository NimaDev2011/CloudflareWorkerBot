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
                case ConversationStep.AuthChoice:
                    await HandleAuthChoiceStep(bot, chatId, session, text, ct);
                    break;
                case ConversationStep.Email:
                    await HandleEmailStep(bot, chatId, session, text, ct);
                    break;
                case ConversationStep.ApiToken:
                    await HandleApiTokenStep(bot, chatId, session, text, ct);
                    break;
                case ConversationStep.GlobalApiKey:
                    await HandleGlobalApiKeyStep(bot, chatId, session, text, ct);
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

    private async Task HandleAuthChoiceStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (input == "1")
        {
            session.UseGlobalApiKey = true;
            session.CurrentStep = ConversationStep.Email;
            await bot.SendMessage(chatId,
                "<b>Global API Key selected!</b>\n\n" +
                "First, send me the <b>email</b> you used to sign up for Cloudflare:",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        else         if (input == "2")
        {
            session.UseGlobalApiKey = false;
            session.CurrentStep = ConversationStep.ApiToken;
            await bot.SendMessage(chatId,
                "<b>API Token selected!</b>\n\n" +
                "Open this link to create a token with the right permissions pre-selected:\n\n" +
                "<code>https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=%5B%7B%22key%22%3A%22workers_scripts%22%2C%22type%22%3A%22edit%22%7D%2C%7B%22key%22%3A%22workers_kv_storage%22%2C%22type%22%3A%22edit%22%7D%5D&accountId=*</code>\n\n" +
                "Just review the permissions and click <b>Create Token</b>.\n\n" +
                "Send me the token (shown only once!):",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        else
        {
            await bot.SendMessage(chatId, "Please send <b>1</b> or <b>2</b>:",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    private async Task HandleEmailStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input) || !input.Contains('@'))
        {
            await bot.SendMessage(chatId, "Please enter a valid email address.", cancellationToken: ct);
            return;
        }
        session.Email = input;
        session.CurrentStep = ConversationStep.GlobalApiKey;
        await bot.SendMessage(chatId,
            "<b>Email saved!</b>\n\n" +
            "Now go to <code>dash.cloudflare.com/profile/api-tokens</code>\n" +
            "Scroll to <b>API Keys</b> > click <b>View</b> next to Global API Key\n" +
            "Enter your password to reveal it, then send it here:",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleGlobalApiKeyStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            await bot.SendMessage(chatId, "Please enter a valid Global API Key.", cancellationToken: ct);
            return;
        }
        session.ApiToken = input;
        session.CurrentStep = ConversationStep.AccountId;
        await bot.SendMessage(chatId,
            "<b>Global API Key saved!</b>\n\n" +
            "Now send me your <b>Account ID</b>.\n" +
            "Find it at <code>dash.cloudflare.com</code> in the right sidebar under Account Details:",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleApiTokenStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            await bot.SendMessage(chatId, "Please enter a valid API token.", cancellationToken: ct);
            return;
        }
        session.ApiToken = input;

        await bot.SendMessage(chatId, "Fetching your Cloudflare accounts...", cancellationToken: ct);

        try
        {
            var accounts = await _cloudflareApi.GetAccountsAsync(input, ct);

            if (accounts.Count == 0)
            {
            await bot.SendMessage(chatId,
                "No accounts found for this token. Make sure you used the link provided and the token has <b>Workers Scripts Edit</b> and <b>Workers KV Storage Edit</b> permissions.\n\nSend /start to try again.",
                parseMode: ParseMode.Html, cancellationToken: ct);
                session.CurrentStep = ConversationStep.Error;
                return;
            }

            if (accounts.Count == 1)
            {
                session.AccountId = accounts[0].Id;
                session.CurrentStep = ConversationStep.WorkerName;
                await bot.SendMessage(chatId,
                    $"<b>Account found:</b> {EscapeHtml(accounts[0].Name)}\n" +
                    $"<b>Account ID:</b> <code>{accounts[0].Id}</code>\n\n" +
                    "Please enter a <b>Worker name</b> (lowercase letters, numbers, hyphens, 3-63 chars):",
                    parseMode: ParseMode.Html, cancellationToken: ct);
            }
            else
            {
                var accountList = string.Join("\n", accounts.Select((a, i) =>
                    $"<b>{i + 1}</b> - {EscapeHtml(a.Name)} (<code>{a.Id}</code>)"));

                session.AccountId = null;
                session.CurrentStep = ConversationStep.AccountId;
                await bot.SendMessage(chatId,
                    $"<b>Multiple accounts found:</b>\n\n{accountList}\n\nSend the <b>number</b> of the account to use:",
                    parseMode: ParseMode.Html, cancellationToken: ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch accounts for user {UserId}", session.UserId);
            await bot.SendMessage(chatId,
                $"<b>Failed to fetch accounts:</b>\n<code>{EscapeHtml(ex.Message)}</code>\n\n" +
                "Please check your token permissions and try again. Send /start to restart.",
                parseMode: ParseMode.Html, cancellationToken: ct);
            session.CurrentStep = ConversationStep.Error;
        }
    }

    private async Task HandleAccountIdStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            await bot.SendMessage(chatId, "Please enter a valid Account ID.", cancellationToken: ct);
            return;
        }

        // If coming from multi-account selection (API Token path), resolve by number
        if (session.CurrentStep == ConversationStep.AccountId && session.ApiToken is not null && session.AccountId is null)
        {
            if (int.TryParse(input, out var choice) && choice >= 1)
            {
                try
                {
                    var accounts = await _cloudflareApi.GetAccountsAsync(session.ApiToken, ct);
                    if (choice <= accounts.Count)
                    {
                        session.AccountId = accounts[choice - 1].Id;
                        session.CurrentStep = ConversationStep.WorkerName;
                        await bot.SendMessage(chatId,
                            $"<b>Account selected:</b> {EscapeHtml(accounts[choice - 1].Name)}\n\n" +
                            "Please enter a <b>Worker name</b> (lowercase letters, numbers, hyphens, 3-63 chars):",
                            parseMode: ParseMode.Html, cancellationToken: ct);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to fetch accounts for user {UserId}", session.UserId);
                }
            }

            // Fallback: treat as raw Account ID
            session.AccountId = input;
            session.CurrentStep = ConversationStep.WorkerName;
            await bot.SendMessage(chatId,
                "<b>Account ID saved!</b>\n\nPlease enter a <b>Worker name</b> (lowercase letters, numbers, hyphens, 3-63 chars):",
                parseMode: ParseMode.Html, cancellationToken: ct);
            return;
        }

        // Global API Key path — manual Account ID input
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
            "<b>Worker name saved!</b>\n\nPlease enter an <b>Admin secret value</b> (stored as the ADMIN variable):",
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
        session.CurrentStep = ConversationStep.Deploying;
        await bot.SendMessage(chatId,
            "<b>All data collected!</b>\n\nStarting deployment pipeline...",
            parseMode: ParseMode.Html, cancellationToken: ct);
        await RunDeploymentAsync(bot, chatId, session, ct);
    }

    private async Task RunDeploymentAsync(ITelegramBotClient bot, long chatId, UserSession session, CancellationToken ct)
    {
        var completed = new List<string>();
        var kvName = $"kv-{Guid.NewGuid().ToString("N")[..8]}";

        try
        {
            await bot.SendMessage(chatId,
                "<b>Step 1/4:</b> Deploying Worker script...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            var scriptContent = WorkerScript.GetScript();
            var metadataJson = WorkerScript.GetMetadataJson();

            await _cloudflareApi.DeployWorkerAsync(
                session.ApiToken!, session.AccountId!, session.WorkerName!,
                scriptContent, metadataJson, session.UseGlobalApiKey, session.Email, ct);

            await _cloudflareApi.EnableWorkersDevAsync(
                session.ApiToken!, session.AccountId!, session.WorkerName!,
                session.UseGlobalApiKey, session.Email, ct);

            completed.Add("Worker script deployed");

            await bot.SendMessage(chatId,
                "<b>Step 2/4:</b> Creating KV namespace...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            var kvId = await _cloudflareApi.CreateKvNamespaceAsync(
                session.ApiToken!, session.AccountId!, kvName,
                session.UseGlobalApiKey, session.Email, ct);

            completed.Add($"KV namespace '{kvName}' created");

            await bot.SendMessage(chatId,
                "<b>Step 3/4:</b> Binding KV namespace to Worker...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            var boundMetadata = WorkerScript.GetMetadataJson(kvId);
            await _cloudflareApi.DeployWorkerAsync(
                session.ApiToken!, session.AccountId!, session.WorkerName!,
                scriptContent, boundMetadata, session.UseGlobalApiKey, session.Email, ct);

            completed.Add("KV namespace bound to Worker");

            await bot.SendMessage(chatId,
                "<b>Step 4/4:</b> Setting Admin secret...",
                parseMode: ParseMode.Html, cancellationToken: ct);

            await _cloudflareApi.SetSecretViaWranglerAsync(
                session.ApiToken!, session.AccountId!, session.WorkerName!,
                "ADMIN", session.AdminSecret!, session.UseGlobalApiKey, session.Email, ct);

            completed.Add("Admin secret configured");

            var subdomain = await _cloudflareApi.GetWorkersDevSubdomainAsync(
                session.ApiToken!, session.AccountId!, session.UseGlobalApiKey, session.Email, ct);

            var successMsg = $"""
                <b>Deployment Complete!</b>

                {string.Join("\n", completed.Select(s => $"  \u2713 {s}"))}

                <b>Worker name:</b> <code>{session.WorkerName}</code>

                <b>Your Worker URL:</b>
                <code>https://{session.WorkerName}.{subdomain}.workers.dev/admin?key={session.AdminSecret}</code>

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
