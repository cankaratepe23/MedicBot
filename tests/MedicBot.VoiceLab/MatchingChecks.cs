using MedicBot.Voice;
using MedicBot.Voice.Matching;

namespace MedicBot.VoiceLab;

internal static class MatchingChecks
{
    public static int Run()
    {
        var failed = 0;

        void Equal(string? expected, string? actual, string what)
        {
            if (expected == actual)
            {
                return;
            }

            failed++;
            Console.WriteLine($"FAIL  {what}: expected '{expected}', got '{actual}'");
        }

        foreach (var (text, words) in new[]
                 {
                     ("ZURNA İKİ", "zurna iki"), ("zurna2", "zurna iki"), ("IŞIK", "ışık"), ("1 saniye geçti", "bir saniye geçti"),
                     ("3 2 1", "üç iki bir"), ("1453", "bin dört yüz elli üç"), ("100", "yüz"), ("2015", "iki bin on beş"), ("007", "sıfır sıfır yedi"),
                     ("0", "sıfır"), ("20000", "yirmi bin"), ("Ankara'nın bağları!", "ankaranın bağları"), ("i\u0307ki", "iki"), ("...", ""), ("kâğıt", "kağıt")
                 })
        {
            Equal(words, string.Join(' ', SpokenText.Words(text)), $"Words of '{text}'");
        }

        var matcher = new TrackMatcher(new (string, string[])[]
        {
            ("hoppala", []), ("bruh", []), ("bruh 2", []), ("zurna iki", []), ("allahım ya", []), ("allah kahretsin sizi ya", []),
            ("kaç gol attın bugün", []), ("çal keke çal", []), ("nah nah", []), ("kat", []), ("this fucking guy", ["dis faking gay"]),
            ("bana bir şey söyle", []), ("sana bir şey söyle", ["söyleyeceğim var"])
        }.Select(t => new SpokenTrack(t.Item1, [t.Item1, ..t.Item2])));
        foreach (var (heard, expected) in new[]
                 {
                     ("hoppala", "hoppala"), ("hopala", "hoppala"), ("Hoppala çal", "hoppala"), ("çal hoppala", "hoppala"), ("hop pala", "hoppala"),
                     ("bruh", "bruh"), ("bruh iki", "bruh 2"), ("zurna 2", "zurna iki"), ("allahım", "allahım ya"),
                     ("allah kahretsin", "allah kahretsin sizi ya"), ("kaç gol attın", "kaç gol attın bugün"), ("bruk", "bruh"), ("çal keke çal", "çal keke çal"),
                     ("dis feykin gay", "this fucking guy"), ("kat", "kat"), ("kap", null),
                     ("", null), ("çal", null), ("kaç", null), ("bugün hava çok güzel", null), ("napıyorsun abi", null), ("kitap", null),
                     ("söyleyeceğim var", "sana bir şey söyle"), ("sana bir şey söyle", "sana bir şey söyle")
                 })
        {
            Equal(expected, matcher.Find(heard).Track?.Id, $"Track for '{heard}'");
        }

        var wake = new WakePhrase(["hey medic", "hey medik"]);
        foreach (var (heard, rest) in new[]
                 {
                     ("hey medic hoppala", "hoppala"), ("Hey Medik, zurna 2 çal", "zurna iki çal"), ("heymedik hoppala", "hoppala"), ("hey medi hoppala", "hoppala"),
                     ("ya hey medic hoppala", "hoppala"), ("hey medic", ""), ("medikal malzeme", null), ("hey millet toplanın", null), ("hoppala", null),
                     ("dün akşam oturdum hey medic hoppala", null), ("", null),
                     // Close to the phrase, but normal words. A track name right behind them is allowed, because recognizers write such things for "hey medic".
                     ("gelmedi", null), ("gelmedik", ""), ("daha gelmedik yok artık", null), ("haber vermedi yok artık", null), ("daha gelmedi yok artık", null), ("gitmedi hoppala", null),
                     ("medic", null), ("değmedik hoppala", "hoppala"), ("eymedik hoppala", "hoppala"), ("hay medik", "")
                 })
        {
            Equal(rest, wake.Remove(heard) is { } found ? string.Join(' ', found.Rest[0]) : null, $"Words after the wake phrase in '{heard}'");
        }

        foreach (var (heard, expected) in new[]
                 {
                     ("heymedikhoppala", "hoppala"), ("heyme dikhoppala", "hoppala"), ("heymedikzurna iki", "zurna iki"), ("heymedikbruh", "bruh"), ("heymedikbruh çal", "bruh"),
                     ("hey medik", null), ("bugün hey nasılsın", null)
                 })
        {
            Equal(expected, wake.Remove(heard) is { } found ? matcher.Find(found.Rest).Track?.Id : null, $"Track for '{heard}'");
        }

        // Pieces of speech with the second they end in, and the track that plays with the second it starts. "~" is speech that begins.
        foreach (var (pieces, expected) in new[]
                 {
                     ("1.0 hey medik hoppala", "hoppala 1.0"), ("1.0 hey medik|2.0 hoppala", "hoppala 2.0"), ("1.0 hey medik|6.5 hoppala", ""),
                     ("1.0 hey medik bruh", "bruh 1.5"), ("1.0 hey medik bruh|1.3 ~|1.9 iki", "bruh 2 1.9"),
                     ("1.0 hey medik kaç gol|1.3 ~|2.2 attın bugün", "kaç gol attın bugün 2.2"),
                     ("1.0 hey medik hopala|1.3 ~|2.5 dün çok güldüm ya", "hoppala 3.0"),
                     ("1.0 hey medik bugün hava çok güzel", ""), ("1.0 hoppala", ""), ("1.0 hey medik|1.5 ~|1.8 |2.5 hoppala", "hoppala 2.5"),
                     ("1.0 hey medik kaç gol|1.3 ~|2.0 hey medik hoppala", "hoppala 2.0"), ("1.0 hey medik hopala|1.2 ~", "hoppala 11.2"),
                     ("1.0 heymedikbruh", "bruh 1.5"), ("1.0 heymedikat|3.0 hoppala", "hoppala 3.0"), ("1.0 gelmedi|2.0 hoppala", ""), ("1.0 gelmedik|2.5 hoppala", ""), ("1.0 değmedik|1.4 ~|2.5 hoppala", "hoppala 2.5"),
                     ("1.0 hey medik bruh|1.1 ~|1.1 ~|1.2 |2.5 iki", "bruh 2 2.5"), ("0.5 ~|0.9 ~|1.0 hey medik bruh|1.8 iki", "bruh 2 1.8"),
                     ("1.0 hey medik hopala|1.3 ~|1.5 ya dün|1.6 ~|1.8 çok güldüm|1.9 ~|2.1 sonra eve|2.2 ~|2.4 gittik işte|2.5 ~|2.7 neyse", "hoppala 2.7")
                 })
        {
            Equal(expected, Simulate(matcher, pieces), $"Plays for '{pieces}'");
        }

        // The output of "try".
        var lines = new List<string>();
        var trial = new Trial(matcher, lines.Add);
        foreach (var text in new[] { "bugün hava güzel", "HEY MEDİC HOPPALA", "HEY MEDİC ABCDEFGHIJ" })
        {
            trial.Handle(new SpeechStarted(1, 2));
            trial.Handle(new SpeechHeard(1, 2, text, 1000, 100));
            trial.Tick(DateTime.UtcNow.AddSeconds(10));
        }

        Equal("WOULD PLAY: hoppala", string.Join('|', lines.Where(line => line.StartsWith("WOULD"))), "Try plays only the known sound");
        Equal("1", lines.Count(line => line.Contains("no sound fits")).ToString(), "Try explains what did not fit");

        Console.WriteLine(failed == 0 ? "All checks passed." : $"{failed} checks failed.");
        return failed == 0 ? 0 : 1;
    }

    private static string Simulate(TrackMatcher matcher, string script)
    {
        var detector = new VoiceCommandDetector(new WakePhrase(["hey medic", "hey medik"]));
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var pieces = new Queue<(int At, string Text)>(script.Split('|').Select(p => p.Split(' ', 2))
            .Select(p => ((int)Math.Round(double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture) * 10), p[1])));
        var plays = new List<string>();
        for (var tenths = 0; tenths < 150; tenths++)
        {
            var now = start.AddMilliseconds(tenths * 100);
            var commands = new List<VoiceCommand>();
            while (pieces.TryPeek(out var piece) && piece.At == tenths)
            {
                pieces.Dequeue();
                if (piece.Text == "~")
                {
                    detector.SpeechStarted(1, 2, now);
                }
                else if (detector.SpeechHeard(1, 2, piece.Text, matcher, now) is { } command)
                {
                    commands.Add(command);
                }
            }

            commands.AddRange(detector.Finished(_ => matcher, now));
            plays.AddRange(commands.Where(c => c.Match.Track is not null).Select(c => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{c.Match.Track!.Id} {tenths / 10.0:0.0}")));
        }

        return string.Join(", ", plays);
    }
}
