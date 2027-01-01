using System.Text.Json.Serialization;

namespace MedicBot.Voice;

// The bot and the listener process exchange these as one JSON object per line.

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(StartRequest), "start")]
[JsonDerivedType(typeof(JoinRequest), "join")]
[JsonDerivedType(typeof(LeaveRequest), "leave")]
public abstract record ListenerRequest;

/// <summary>Always the first one. Sent this way, because other programs on the computer can read arguments.</summary>
public sealed record StartRequest(string Token, string ModelFolder) : ListenerRequest
{
    public override string ToString() => nameof(StartRequest);
}

/// <param name="Speakers">Only these people are listened to. Sound from everyone else is thrown away unread.</param>
public sealed record JoinRequest(ulong GuildId, ulong ChannelId, ulong[] Speakers) : ListenerRequest;

public sealed record LeaveRequest(ulong GuildId) : ListenerRequest;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ListenerReady), "ready")]
[JsonDerivedType(typeof(ListenerJoined), "joined")]
[JsonDerivedType(typeof(ListenerLeft), "left")]
[JsonDerivedType(typeof(SpeechStarted), "speaking")]
[JsonDerivedType(typeof(SpeechHeard), "heard")]
public abstract record ListenerEvent;

public sealed record ListenerReady(ulong BotId) : ListenerEvent;

public sealed record ListenerJoined(ulong GuildId, ulong ChannelId) : ListenerEvent;

/// <param name="WasAsked">It answers a <see cref="LeaveRequest" />. Otherwise it could not join, or somebody removed it.</param>
public sealed record ListenerLeft(ulong GuildId, string Reason, bool WasAsked) : ListenerEvent;

public sealed record SpeechStarted(ulong GuildId, ulong UserId) : ListenerEvent;

/// <param name="Text">What was said since the last short pause. Personal: never log or store it.</param>
/// <param name="AudioMilliseconds">How long the speech was.</param>
/// <param name="WaitMilliseconds">From the end of the speech until this message, without the pause that ends it.</param>
public sealed record SpeechHeard(ulong GuildId, ulong UserId, string Text, int AudioMilliseconds, int WaitMilliseconds) : ListenerEvent;
