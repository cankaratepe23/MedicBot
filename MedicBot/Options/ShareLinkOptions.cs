namespace MedicBot.Options;

public class ShareLinkOptions
{
    public const string SectionName = "ShareLinks";

    /// <summary>Where people open share links. Only <c>/s/*</c> of this address has to reach the bot.</summary>
    public string BaseUrl { get; set; } = "https://medicbot.comaristan.com";
}
