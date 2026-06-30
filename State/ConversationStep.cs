namespace CloudflareWorkerBot.State;

public enum ConversationStep
{
    Start,
    AuthChoice,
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
