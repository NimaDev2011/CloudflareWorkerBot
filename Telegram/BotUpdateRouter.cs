using CloudflareWorkerBot.Cloudflare;
using CloudflareWorkerBot.Services;
using CloudflareWorkerBot.State;
using CloudflareWorkerBot.Templates;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace CloudflareWorkerBot.Telegram;

public sealed class BotUpdateRouter
{
    private readonly UserSessionManager _sessionManager;
    private readonly ConversationHandler _conversationHandler;
    private readonly CloudflareApiService _cloudflareApi;
    private readonly CleanIpCache _cleanIpCache;
    private readonly CleanIpScannerService _scannerService;
    private readonly ILogger<BotUpdateRouter> _logger;

    public BotUpdateRouter(
        UserSessionManager sessionManager,
        ConversationHandler conversationHandler,
        CloudflareApiService cloudflareApi,
        CleanIpCache cleanIpCache,
        CleanIpScannerService scannerService,
        ILogger<BotUpdateRouter> logger)
    {
        _sessionManager = sessionManager;
        _conversationHandler = conversationHandler;
        _cloudflareApi = cloudflareApi;
        _cleanIpCache = cleanIpCache;
        _scannerService = scannerService;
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
                var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var command = parts[0].ToLowerInvariant();

                switch (command)
                {
                    case "/start":
                        _sessionManager.ResetSession(userId);
                        var session = _sessionManager.GetOrCreateSession(userId);
                        session.CurrentStep = ConversationStep.DeploymentChoice;
                        session.LastActivity = DateTime.UtcNow;
                        await bot.SendMessage(chatId,
                            "<b>Welcome to CloudflareWorkerBot!</b>\n\n" +
                            "This bot deploys a Cloudflare Worker to your account.\n\n" +
                            "<b>You need a free Cloudflare account.</b> If you don't have one:\n" +
                            "Go to <a href=\"https://dash.cloudflare.com/sign-up\">https://dash.cloudflare.com/sign-up</a>\n\n" +
                            "<b>What would you like to deploy?</b>\n\n" +
                            "<b>1 - Edge Tunnel</b>\n" +
                            "SOCKS5/HTTP/WebSocket reverse proxy with admin panel.\n\n" +
                            "<b>2 - BPB Panel</b>\n" +
                            "BPB Panel with subscription management.\n\n" +
                            "<b>3 - Nahan</b>\n" +
                            "Nahan with D1 database and sync panel.\n\n" +
                            "<b>4 - Yonggekkk</b>\n" +
                            "Yonggekkk with auto-generated UUID.\n\n" +
                            "Send <b>1</b>, <b>2</b>, <b>3</b>, or <b>4</b>:",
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
                        if (parts.Length > 1)
                            await HandleWorkerStatusAsync(bot, chatId, userId, parts[1], ct);
                        else
                            await HandleSessionStatusAsync(bot, chatId, userId, ct);
                        return;

                    case "/list":
                        await HandleListWorkersAsync(bot, chatId, userId, ct);
                        return;

                    case "/delete":
                        if (parts.Length < 2)
                        {
                            await bot.SendMessage(chatId, "Usage: /delete <worker-name>",
                                cancellationToken: ct);
                            return;
                        }
                        await HandleDeleteWorkerAsync(bot, chatId, userId, parts[1], ct);
                        return;

                    case "/analytics":
                        if (parts.Length < 2)
                        {
                            await bot.SendMessage(chatId, "Usage: /analytics <worker-name>",
                                cancellationToken: ct);
                            return;
                        }
                        await HandleAnalyticsAsync(bot, chatId, userId, parts[1], ct);
                        return;

                    case "/kv":
                        await HandleKvCommandAsync(bot, chatId, userId, parts, ct);
                        return;

                    case "/destroy":
                        await HandleDestroyAsync(bot, chatId, userId, ct);
                        return;

                    case "/info":
                        await HandleInfoAsync(bot, chatId, userId, ct);
                        return;

                    case "/cleanip":
                        await HandleCleanIpAsync(bot, chatId, ct);
                        return;

                    case "/scanip":
                        await HandleScanIpAsync(bot, chatId, ct);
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

    // --- Help ---

    private async Task HandleHelpAsync(ITelegramBotClient bot, long chatId, CancellationToken ct)
    {
        const string helpMessage = """
            <b>CloudflareWorkerBot - Help</b>

            <b>Deployment:</b>
              /start  - Deploy a new Worker (Edge Tunnel or BPB)

            <b>Worker Management:</b>
              /list        - List all workers in your account
              /status NAME - Check worker status
              /delete NAME - Delete a worker
              /analytics NAME - View worker analytics

            <b>KV Storage:</b>
              /kv list              - List KV namespaces
              /kv keys NAMESPACE    - List keys in a namespace
              /kv get NAMESPACE KEY - Read a KV value
              /kv put NAMESPACE KEY VALUE - Write a KV value
              /kv del NAMESPACE KEY - Delete a KV key

            <b>Clean IP:</b>
              /cleanip - Show cached clean Cloudflare IPs
              /scanip  - Manually trigger a clean IP scan

            <b>Account:</b>
              /info    - Account overview
              /destroy - Remove all bot-deployed workers + KV
              /status  - Current session status
              /cancel  - Cancel current session
            """;

        await bot.SendMessage(chatId, helpMessage,
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    // --- Session Status ---

    private async Task HandleSessionStatusAsync(ITelegramBotClient bot, long chatId, long userId, CancellationToken ct)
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
            $"Admin Secret: {(session.AdminSecret is not null ? "\u2713" : "\u2717")}\n\n" +
            $"Last activity: {session.LastActivity:HH:mm:ss} UTC",
            parseMode: ParseMode.Html, cancellationToken: ct);
    }

    // --- Worker Management ---

    private async Task HandleListWorkersAsync(ITelegramBotClient bot, long chatId, long userId, CancellationToken ct)
    {
        if (!TryGetCredentials(userId, out var apiToken, out var accountId))
        {
            await bot.SendMessage(chatId, "No active session. Send /start first.",
                cancellationToken: ct);
            return;
        }

        try
        {
            var workers = await _cloudflareApi.ListWorkersAsync(apiToken, accountId, ct);
            if (workers.Count == 0)
            {
                await bot.SendMessage(chatId, "No workers found in this account.",
                    cancellationToken: ct);
                return;
            }

            var list = string.Join("\n", workers.Select(w =>
                $"  \u2022 <code>{w.Id}</code>\n    Modified: {w.ModifiedOn}"));

            await bot.SendMessage(chatId,
                $"<b>Workers ({workers.Count}):</b>\n\n{list}",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list workers for user {UserId}", userId);
            await bot.SendMessage(chatId,
                $"<b>Error:</b> <code>{EscapeHtml(ex.Message)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    private async Task HandleWorkerStatusAsync(ITelegramBotClient bot, long chatId, long userId, string workerName, CancellationToken ct)
    {
        if (!TryGetCredentials(userId, out var apiToken, out var accountId))
        {
            await bot.SendMessage(chatId, "No active session. Send /start first.",
                cancellationToken: ct);
            return;
        }

        try
        {
            var settings = await _cloudflareApi.GetWorkerSettingsAsync(apiToken, accountId, workerName, ct);
            var routes = settings.Routes.Count > 0
                ? string.Join("\n", settings.Routes.Select(r => $"  \u2022 {r.Pattern}"))
                : "  (none)";

            await bot.SendMessage(chatId,
                $"<b>Worker: {EscapeHtml(settings.Name)}</b>\n\n" +
                $"ID: <code>{settings.Id}</code>\n" +
                $"workers.dev: <b>{(settings.WorkersDev ? "enabled" : "disabled")}</b>\n" +
                $"Routes:\n{routes}",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get worker status for user {UserId}", userId);
            await bot.SendMessage(chatId,
                $"<b>Error:</b> <code>{EscapeHtml(ex.Message)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    private async Task HandleDeleteWorkerAsync(ITelegramBotClient bot, long chatId, long userId, string workerName, CancellationToken ct)
    {
        if (!TryGetCredentials(userId, out var apiToken, out var accountId))
        {
            await bot.SendMessage(chatId, "No active session. Send /start first.",
                cancellationToken: ct);
            return;
        }

        try
        {
            await _cloudflareApi.DeleteWorkerAsync(apiToken, accountId, workerName, ct);
            await bot.SendMessage(chatId,
                $"<b>Worker deleted:</b> <code>{EscapeHtml(workerName)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete worker for user {UserId}", userId);
            await bot.SendMessage(chatId,
                $"<b>Error:</b> <code>{EscapeHtml(ex.Message)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    private async Task HandleAnalyticsAsync(ITelegramBotClient bot, long chatId, long userId, string workerName, CancellationToken ct)
    {
        if (!TryGetCredentials(userId, out var apiToken, out var accountId))
        {
            await bot.SendMessage(chatId, "No active session. Send /start first.",
                cancellationToken: ct);
            return;
        }

        try
        {
            var analytics = await _cloudflareApi.GetWorkerAnalyticsAsync(apiToken, accountId, workerName, ct);
            var totalRequests = analytics.Requests.Values.Sum();
            var totalErrors = analytics.Errors.Values.Sum();
            var totalCpu = analytics.CpuTime.Values.Sum();

            await bot.SendMessage(chatId,
                $"<b>Analytics: {EscapeHtml(workerName)}</b>\n\n" +
                $"Requests: <b>{totalRequests:N0}</b>\n" +
                $"Errors: <b>{totalErrors:N0}</b>\n" +
                $"CPU Time: <b>{totalCpu:N0}ms</b>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get analytics for user {UserId}", userId);
            await bot.SendMessage(chatId,
                $"<b>Error:</b> <code>{EscapeHtml(ex.Message)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    // --- KV Storage ---

    private async Task HandleKvCommandAsync(ITelegramBotClient bot, long chatId, long userId, string[] parts, CancellationToken ct)
    {
        if (!TryGetCredentials(userId, out var apiToken, out var accountId))
        {
            await bot.SendMessage(chatId, "No active session. Send /start first.",
                cancellationToken: ct);
            return;
        }

        if (parts.Length < 2)
        {
            await bot.SendMessage(chatId,
                "Usage:\n" +
                "/kv list - List namespaces\n" +
                "/kv keys NAMESPACE - List keys\n" +
                "/kv get NAMESPACE KEY - Read value\n" +
                "/kv put NAMESPACE KEY VALUE - Write value\n" +
                "/kv del NAMESPACE KEY - Delete key",
                cancellationToken: ct);
            return;
        }

        var subCommand = parts[1].ToLowerInvariant();

        try
        {
            switch (subCommand)
            {
                case "list":
                    var namespaces = await _cloudflareApi.ListKvNamespacesAsync(apiToken, accountId, ct);
                    if (namespaces.Count == 0)
                    {
                        await bot.SendMessage(chatId, "No KV namespaces found.",
                            cancellationToken: ct);
                        return;
                    }
                    var nsList = string.Join("\n", namespaces.Select(n =>
                        $"  \u2022 <code>{n.Id}</code> ({n.Title})"));
                    await bot.SendMessage(chatId,
                        $"<b>KV Namespaces ({namespaces.Count}):</b>\n\n{nsList}",
                        parseMode: ParseMode.Html, cancellationToken: ct);
                    break;

                case "keys":
                    if (parts.Length < 3)
                    {
                        await bot.SendMessage(chatId, "Usage: /kv keys <namespace-id>",
                            cancellationToken: ct);
                        return;
                    }
                    var keys = await _cloudflareApi.ListKvKeysAsync(apiToken, accountId, parts[2], ct);
                    if (keys.Count == 0)
                    {
                        await bot.SendMessage(chatId, "No keys found in this namespace.",
                            cancellationToken: ct);
                        return;
                    }
                    var keyList = string.Join("\n", keys.Select(k =>
                        $"  \u2022 <code>{k.Name}</code>"));
                    await bot.SendMessage(chatId,
                        $"<b>Keys in namespace ({keys.Count}):</b>\n\n{keyList}",
                        parseMode: ParseMode.Html, cancellationToken: ct);
                    break;

                case "get":
                    if (parts.Length < 4)
                    {
                        await bot.SendMessage(chatId, "Usage: /kv get <namespace-id> <key>",
                            cancellationToken: ct);
                        return;
                    }
                    var value = await _cloudflareApi.GetKvValueAsync(apiToken, accountId, parts[2], parts[3], ct);
                    var display = value.Length > 3000 ? value[..3000] + "..." : value;
                    await bot.SendMessage(chatId,
                        $"<b>Value of {EscapeHtml(parts[3])}:</b>\n\n<code>{EscapeHtml(display)}</code>",
                        parseMode: ParseMode.Html, cancellationToken: ct);
                    break;

                case "put":
                    if (parts.Length < 5)
                    {
                        await bot.SendMessage(chatId, "Usage: /kv put <namespace-id> <key> <value>",
                            cancellationToken: ct);
                        return;
                    }
                    var putValue = string.Join(' ', parts[4..]);
                    await _cloudflareApi.WriteKvValueAsync(apiToken, accountId, parts[2], parts[3], putValue, ct);
                    await bot.SendMessage(chatId,
                        $"<b>Value written</b> to key <code>{EscapeHtml(parts[3])}</code>",
                        parseMode: ParseMode.Html, cancellationToken: ct);
                    break;

                case "del":
                case "delete":
                    if (parts.Length < 4)
                    {
                        await bot.SendMessage(chatId, "Usage: /kv del <namespace-id> <key>",
                            cancellationToken: ct);
                        return;
                    }
                    await _cloudflareApi.DeleteKvKeyAsync(apiToken, accountId, parts[2], parts[3], ct);
                    await bot.SendMessage(chatId,
                        $"<b>Key deleted:</b> <code>{EscapeHtml(parts[3])}</code>",
                        parseMode: ParseMode.Html, cancellationToken: ct);
                    break;

                default:
                    await bot.SendMessage(chatId, "Unknown /kv subcommand. Use /kv for help.",
                        cancellationToken: ct);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "KV operation failed for user {UserId}", userId);
            await bot.SendMessage(chatId,
                $"<b>Error:</b> <code>{EscapeHtml(ex.Message)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    // --- Destroy & Info ---

    private async Task HandleDestroyAsync(ITelegramBotClient bot, long chatId, long userId, CancellationToken ct)
    {
        if (!TryGetCredentials(userId, out var apiToken, out var accountId))
        {
            await bot.SendMessage(chatId, "No active session. Send /start first.",
                cancellationToken: ct);
            return;
        }

        try
        {
            var workers = await _cloudflareApi.ListWorkersAsync(apiToken, accountId, ct);
            var namespaces = await _cloudflareApi.ListKvNamespacesAsync(apiToken, accountId, ct);

            var deletedWorkers = 0;
            foreach (var w in workers)
            {
                await _cloudflareApi.DeleteWorkerAsync(apiToken, accountId, w.Id, ct);
                deletedWorkers++;
            }

            var deletedNs = 0;
            foreach (var ns in namespaces)
            {
                await _cloudflareApi.DeleteKvNamespaceAsync(apiToken, accountId, ns.Id, ct);
                deletedNs++;
            }

            await bot.SendMessage(chatId,
                $"<b>Destroy complete!</b>\n\n" +
                $"  Deleted {deletedWorkers} worker(s)\n" +
                $"  Deleted {deletedNs} KV namespace(s)",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Destroy failed for user {UserId}", userId);
            await bot.SendMessage(chatId,
                $"<b>Error:</b> <code>{EscapeHtml(ex.Message)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    private async Task HandleInfoAsync(ITelegramBotClient bot, long chatId, long userId, CancellationToken ct)
    {
        if (!TryGetCredentials(userId, out var apiToken, out var accountId))
        {
            await bot.SendMessage(chatId, "No active session. Send /start first.",
                cancellationToken: ct);
            return;
        }

        try
        {
            var workers = await _cloudflareApi.ListWorkersAsync(apiToken, accountId, ct);
            var namespaces = await _cloudflareApi.ListKvNamespacesAsync(apiToken, accountId, ct);
            var subdomain = await _cloudflareApi.GetWorkersDevSubdomainAsync(apiToken, accountId, ct);

            await bot.SendMessage(chatId,
                $"<b>Account Overview</b>\n\n" +
                $"Account ID: <code>{accountId}</code>\n" +
                $"workers.dev: <code>{(string.IsNullOrEmpty(subdomain) ? "(not set)" : subdomain + ".workers.dev")}</code>\n" +
                $"Workers: <b>{workers.Count}</b>\n" +
                $"KV Namespaces: <b>{namespaces.Count}</b>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get info for user {UserId}", userId);
            await bot.SendMessage(chatId,
                $"<b>Error:</b> <code>{EscapeHtml(ex.Message)}</code>",
                parseMode: ParseMode.Html, cancellationToken: ct);
        }
    }

    // --- Clean IP ---

    private async Task HandleCleanIpAsync(ITelegramBotClient bot, long chatId, CancellationToken ct)
    {
        if (_cleanIpCache.Ips.Count == 0)
        {
            if (_cleanIpCache.IsRunning)
            {
                await bot.SendMessage(chatId, "Scan is currently in progress. Check back later with /cleanip.",
                    cancellationToken: ct);
            }
            else
            {
                var statusMsg = "No clean IPs available yet.";
                if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CLEANIP_CONFIG_URL")))
                    statusMsg += " The first scan runs after a few minutes. Try /scanip to start one now.";
                else
                    statusMsg += " Set the CLEANIP_CONFIG_URL environment variable to enable scanning.";

                await bot.SendMessage(chatId, statusMsg, cancellationToken: ct);
            }
            return;
        }

        var resultMsg = $"<b>Clean Cloudflare IPs</b>\n\n" +
                  $"Powered by <a href=\"https://github.com/MatinSenPai/SenPaiScanner\">SenPaiScanner</a>\n" +
                  $"Last updated: <b>{_cleanIpCache.LastUpdated:yyyy-MM-dd HH:mm:ss} UTC</b>\n" +
                  $"Total: <b>{_cleanIpCache.Ips.Count}</b>\n\n";

        var top = _cleanIpCache.Ips.Take(10).ToList();
        for (var i = 0; i < top.Count; i++)
            resultMsg += $"  <b>{i + 1}.</b> <code>{EscapeHtml(top[i])}</code>\n";

        if (_cleanIpCache.Ips.Count > 10)
            resultMsg += $"\n... and {_cleanIpCache.Ips.Count - 10} more.";

        await bot.SendMessage(chatId, resultMsg, parseMode: ParseMode.Html, cancellationToken: ct);
    }

    private async Task HandleScanIpAsync(ITelegramBotClient bot, long chatId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CLEANIP_CONFIG_URL")))
        {
            await bot.SendMessage(chatId,
                "<b>Clean IP scanner is not configured.</b>\n\nSet the <code>CLEANIP_CONFIG_URL</code> environment variable with your VLESS/Trojan/VMess config URL.",
                parseMode: ParseMode.Html, cancellationToken: ct);
            return;
        }

        if (_cleanIpCache.IsRunning)
        {
            await bot.SendMessage(chatId, "Scan is already in progress. Check results with /cleanip.",
                cancellationToken: ct);
            return;
        }

        await bot.SendMessage(chatId, "Starting clean IP scan. This may take 10-20 minutes. Check /cleanip for results later.",
            cancellationToken: ct);

        _ = Task.Run(() => _scannerService.RunScanAsync(CancellationToken.None));
    }

    // --- Helpers ---

    private bool TryGetCredentials(long userId, out string apiToken, out string accountId)
    {
        apiToken = "";
        accountId = "";
        if (!_sessionManager.TryGetSession(userId, out var session) ||
            session.ApiToken is null || session.AccountId is null)
            return false;
        apiToken = session.ApiToken;
        accountId = session.AccountId;
        return true;
    }

    private static string EscapeHtml(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
