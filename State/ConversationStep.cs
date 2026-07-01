namespace CloudflareWorkerBot.State;

public enum ConversationStep
{
    Start,
    ApiToken,
    AccountId,
    AdminSecret,
    KvName,
    Deploying,
    Done,
    Error
}
