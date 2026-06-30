namespace CloudflareWorkerBot.State;

public enum ConversationStep
{
    Start,
    AuthChoice,
    Email,
    ApiToken,
    GlobalApiKey,
    AccountId,
    WorkerName,
    AdminSecret,
    KvName,
    Deploying,
    Done,
    Error
}
