namespace MedicBot.Model;

public class AudioTrackDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public List<string>? Aliases { get; set; }
    public List<string>? Tags { get; set; }
    /// <summary>People in every server may use it. Otherwise only members of the whitelisted servers.</summary>
    public bool? IsGlobal { get; set; }
    public bool? IsFavorite { get; set; }
    public bool? CanEdit { get; set; }
    public bool? CanDelete { get; set; }
}