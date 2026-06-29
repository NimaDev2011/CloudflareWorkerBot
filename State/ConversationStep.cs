namespace CloudflareWorkerBot.State;

public enum ConversationStep
{
    Start,
    ApiToken,
    AccountId,
    WorkerName,
    AdminSecret,
    KvName,
    Deploying,
    Done,
    Error
}
