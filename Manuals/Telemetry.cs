namespace Manuals;

using System.Diagnostics;

public sealed class Telemetry : IDisposable
{
    public const string SourceName = nameof(Manuals);

    public const string ChatIdTag = "chat.id";

    public const string UserIdTag = "user.id";

    public const string AiModelTag = "ai.model";

    public const string ChatCountTag = "chat_count";

    public const string MessageCountTag = "message_count";

    public const string VerifiedTag = "verified";

    public const string ListChatsActivity = "manuals.chat.list";

    public const string GetChatActivity = "manuals.chat.get";

    public const string GetMessagesActivity = "manuals.chat.get_messages";

    public const string CreateChatActivity = "manuals.chat.create";

    public const string UpdateTitleActivity = "manuals.chat.update_title";

    public const string DeleteChatActivity = "manuals.chat.delete";

    public const string VerifyOwnershipActivity = "manuals.chat.verify_ownership";

    public const string CompleteChatActivity = "manuals.openai.complete_chat";

    public const string StreamChatActivity = "manuals.openai.stream_chat";

    private readonly ActivitySource _activitySource = new(SourceName, typeof(Telemetry).Assembly.GetName().Version?.ToString());

    public Activity? StartActivity(string name) =>
        _activitySource.StartActivity(name);

    public void Dispose() => _activitySource.Dispose();
}
