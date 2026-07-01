# Auto-Fetch Account ID for API Token Flow

> **For agentic workers:** REQUIRED SUB-SKILL: Use compose:subagent (recommended) or compose:execute to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When a user authenticates via API Token (option 2), automatically fetch their Account ID from the Cloudflare API instead of asking them to find and paste it manually.

**Architecture:** Add a `GetAccountsAsync` method to `CloudflareApiService` that calls `GET /client/v4/accounts`. In the conversation flow, after the user provides an API Token, auto-fetch accounts and resolve the Account ID — show options if multiple accounts exist, use directly if only one.

**Tech Stack:** C# / .NET 10, HttpClient, Cloudflare REST API v4

## Global Constraints

- .NET 10, C# with nullable enabled
- Follow existing code patterns (same auth header logic, same JSON options)
- No new dependencies

---

### Task 1: Add `GetAccountsAsync` to CloudflareApiService

**Files:**
- Modify: `Cloudflare/CloudflareApiService.cs`
- Modify: `Cloudflare/CloudflareModels.cs`

**Interfaces:**
- Produces: `Task<List<AccountResult>> GetAccountsAsync(string apiToken, CancellationToken ct)` — returns list of accounts (id + name)

- [ ] **Step 1: Add AccountResult model to CloudflareModels.cs**

```csharp
public sealed class AccountResult
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
}
```

- [ ] **Step 2: Add GetAccountsAsync to CloudflareApiService.cs**

```csharp
public async Task<List<AccountResult>> GetAccountsAsync(string apiToken, CancellationToken ct)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/client/v4/accounts");
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);

    var response = await _httpClient.SendAsync(request, ct);
    var body = await response.Content.ReadAsStringAsync(ct);

    var apiResponse = JsonSerializer.Deserialize<CloudflareApiResponse<List<AccountResult>>>(body, JsonOptions);
    if (apiResponse is null || !apiResponse.Success || apiResponse.Result is null)
    {
        var errors = string.Join(", ", apiResponse?.Errors.Select(e => e.Message) ?? ["Unknown error"]);
        throw new InvalidOperationException($"Failed to fetch accounts: {errors}");
    }
    return apiResponse.Result;
}
```

- [ ] **Step 3: Verify it compiles**

Run: `dotnet build`
Expected: Build succeeded

- [ ] **Step 4: Commit**

```bash
git add Cloudflare/CloudflareApiService.cs Cloudflare/CloudflareModels.cs
git commit -m "feat: add GetAccountsAsync to fetch account list from Cloudflare API"
```

---

### Task 2: Auto-fetch Account ID in conversation flow

**Files:**
- Modify: `Telegram/ConversationHandler.cs`

**Interfaces:**
- Consumes: `CloudflareApiService.GetAccountsAsync(apiToken, ct)` from Task 1
- Modifies: `HandleApiTokenStep` — after saving token, auto-fetch account(s) and resolve ID

- [ ] **Step 1: Update HandleApiTokenStep in ConversationHandler.cs**

Replace the existing `HandleApiTokenStep` method:

```csharp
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
                "No accounts found for this token. Make sure your token has Account > Workers Scripts > Edit and Account > Workers KV Storage > Edit permissions.\n\nSend /start to try again.",
                cancellationToken: ct);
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
```

- [ ] **Step 2: Update HandleAccountIdStep to handle numbered selection**

Replace the existing `HandleAccountIdStep` method:

```csharp
private async Task HandleAccountIdStep(ITelegramBotClient bot, long chatId, UserSession session, string input, CancellationToken ct)
{
    if (string.IsNullOrWhiteSpace(input))
    {
        await bot.SendMessage(chatId, "Please enter a valid Account ID.", cancellationToken: ct);
        return;
    }

    // If coming from multi-account selection, resolve by number
    if (session.CurrentStep == ConversationStep.AccountId && session.ApiToken is not null)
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

    // Global API Key path — still manual
    session.AccountId = input;
    session.CurrentStep = ConversationStep.WorkerName;
    await bot.SendMessage(chatId,
        "<b>Account ID saved!</b>\n\nPlease enter a <b>Worker name</b> (lowercase letters, numbers, hyphens, 3-63 chars):",
        parseMode: ParseMode.Html, cancellationToken: ct);
}
```

- [ ] **Step 3: Verify it compiles**

Run: `dotnet build`
Expected: Build succeeded

- [ ] **Step 4: Commit**

```bash
git add Telegram/ConversationHandler.cs
git commit -m "feat: auto-fetch account ID when using API Token authentication"
```
