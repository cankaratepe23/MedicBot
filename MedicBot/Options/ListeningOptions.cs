namespace MedicBot.Options;

/// <summary>The voice trigger. Without a program and a token it does not exist, and nothing else changes.</summary>
public class ListeningOptions
{
    public const string SectionName = "Listening";

    /// <summary>The listener, or a program that starts it, like <c>/usr/bin/nice</c>.</summary>
    public string? Program { get; set; }

    public string Arguments { get; set; } = "";

    /// <summary>Of the second bot account, which does the listening.</summary>
    public string? Token { get; set; }

    public string ModelFolder { get; set; } = "";

    /// <summary>Different spellings of one phrase, separated by commas.</summary>
    public string WakePhrases { get; set; } = "hey medic, hey medik";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Program) && !string.IsNullOrWhiteSpace(Token);
}
