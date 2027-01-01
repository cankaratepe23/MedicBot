using MedicBot.Voice;
using MedicBot.Voice.Matching;

namespace MedicBot.VoiceLab;

/// <summary>Turns what the listener reports into lines that a person can read, with the same rules as MedicBot.</summary>
internal sealed class Trial(TrackMatcher matcher, Action<string> print)
{
    private readonly VoiceCommandDetector _detector = new(new WakePhrase(["hey medic", "hey medik"]));
    private readonly Lock _sync = new();
    private int _heard, _understood, _played;

    public void Handle(ListenerEvent e)
    {
        lock (_sync)
        {
            if (e is SpeechStarted started)
            {
                _detector.SpeechStarted(started.GuildId, started.UserId, DateTime.UtcNow);
            }
            else if (e is SpeechHeard speech)
            {
                _heard++;
                print($"  heard: {(speech.Text.Length == 0 ? "(no words)" : speech.Text)}");
                Decide(_detector.SpeechHeard(speech.GuildId, speech.UserId, speech.Text, matcher, DateTime.UtcNow));
            }
        }
    }

    /// <summary>Call this often: a command is complete when nothing more is said.</summary>
    public void Tick() => Tick(DateTime.UtcNow);

    public void Tick(DateTime now)
    {
        lock (_sync)
        {
            foreach (var command in _detector.Finished(_ => matcher, now))
            {
                Decide(command);
            }
        }
    }

    public void PrintSummary() => print($"{_heard} pieces of speech, \"hey medic\" {_understood} times, {_played} sounds found.");

    private void Decide(VoiceCommand? command)
    {
        if (command is null)
        {
            return;
        }

        _understood++;
        if (command.Match.Track is { } track)
        {
            _played++;
            print($"WOULD PLAY: {track.Id}");
            return;
        }

        var closest = string.Join(", ", command.Match.Candidates.Take(3).Select(c => c.Name));
        print($"\"Hey medic\" understood, but no sound fits \"{command.Words}\". Closest: {(closest.Length == 0 ? "none" : closest)}");
    }
}
