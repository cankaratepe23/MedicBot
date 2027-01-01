using System.Text;

namespace MedicBot.Model;

/// <summary>What happened to the files of an archive.</summary>
public sealed class ArchiveSummary
{
    private const int MaxLength = 1900; // Discord refuses messages above 2000 characters.

    private readonly List<(string File, string Reason)> _skipped = [];

    public int Added { get; private set; }
    public bool IsEmpty => Added == 0 && _skipped.Count == 0;

    public void CountAdded() => Added++;

    public void Skip(string file, string reason) => _skipped.Add((file, reason));

    public override string ToString()
    {
        var text = new StringBuilder(Added switch
        {
            0 => "Nothing was added.",
            1 => "Added 1 sound.",
            _ => $"Added {Added} sounds."
        });
        if (_skipped.Count == 0)
        {
            return text.ToString();
        }

        text.Append($" Skipped {_skipped.Count}:");
        for (var i = 0; i < _skipped.Count; i++)
        {
            var (file, reason) = _skipped[i];
            var name = file.Length > 80 ? file[..79] + "…" : file;
            var line = $"\n- `{name.Replace('`', '\'')}`: {reason}";
            if (text.Length + line.Length > MaxLength)
            {
                return text.Append($"\nand {_skipped.Count - i} more").ToString();
            }

            text.Append(line);
        }

        return text.ToString();
    }
}
