using System.Net;
using System.Text.Json.Nodes;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MedicBot.Harness;

/// <summary>What the bot must do, written as what people do and see.</summary>
public static partial class Scenarios
{
    public static readonly (string Name, Func<World, Task> Run)[] All =
    [
        // Basics
        ("basics: ignores normal chat, unknown commands and other bots", async w =>
        {
            await w.ExpectSilenceAsync(async () =>
            {
                await w.Discord.SayAsync(w.Alice, World.Text, "play hoppala");
                await w.Discord.SayAsync(w.Alice, World.Text, "*nosuchcommand");
                await w.Discord.SayAsync(w.OtherBot, World.Text, "*play hoppala");
            }, "chat that is not a command");
        }),
        ("basics: help lists the commands", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "*help", "play");
        }),
        ("basics: the $ prefix works too", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "$setting get default_score", "10");
        }),
        ("basics: owner commands are refused for others", async w =>
        {
            await w.ExpectSilenceAsync(() => w.Discord.SayAsync(w.Alice, World.Text, "*shutdown"), "*shutdown from a normal user");
            Check.That(!w.Bot.HasExited, "A normal user could shut the bot down.");
        }),

        // Voice commands
        ("listen: nobody is listened to until the server and the person agree", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
            await w.ExpectTextAsync(w.Alice, "*listen", "**off** in this server");
            await w.ExpectTextAsync(w.Alice, "*listen on", "permission");
            await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
            await w.ExpectThumbsUpAsync(w.Owner, "*listen on");
            await Task.Delay(1500);
            Check.That(w.Listener.Joined is null, "The listener joined although nobody agreed to it.");
            await w.ExpectTextAsync(w.Alice, "*listen me", "I listen to you");
            await Wait.UntilAsync("the listener to join", () => w.Listener.Joined == World.Voice, 15);
            Check.Equal(w.Alice.Id.ToString(), string.Join(",", w.Listener.Speakers), "People who are listened to");
            await Task.Delay(200);
            await w.ExpectTextAsync(w.Alice, "*listen", "listening now");
            await w.ExpectThumbsUpAsync(w.Alice, "*listen forget");
            await Wait.UntilAsync("the listener to leave", () => w.Listener.Joined is null);
        }),
        ("listen: saying the phrase and a name plays the track, and the speaker pays", async w =>
        {
            await ListenToAliceAsync(w);
            await w.SetPointsAsync(w.Alice, 100);
            await w.SetPointsAsync(w.Bob, 100);
            var started = w.Lavalink.Started.Count;
            await w.Listener.HearAsync(w.Home, w.Alice, "hey medik hoppala");
            await Wait.UntilAsync("the track to start", () => w.Lavalink.Started.Count > started);
            Check.Contains("hoppala", w.Lavalink.Started[started].ToString()!, "Track");
            await w.PlaysLoggedAsync();
            // Time in voice can earn a point or two meanwhile.
            Check.That(await w.PointsAsync(w.Alice) is >= 90 and < 95, "The speaker did not pay 10 points.");
            Check.That(await w.PointsAsync(w.Bob) >= 100, "Somebody else paid.");
            // In two pieces, with a mistake in the name.
            await w.Listener.HearAsync(w.Home, w.Alice, "hey medik");
            await w.Listener.HearAsync(w.Home, w.Alice, "zurnaa iki");
            await Wait.UntilAsync("the second track to start", () => w.Lavalink.Started.Count > started + 1);
            Check.Contains("zurna iki", w.Lavalink.Started[started + 1].ToString()!, "Second track");
            await w.PlaysLoggedAsync();
            await StopListeningAsync(w);
        }),
        ("listen: normal talk, unknown names and people who did not agree play nothing", async w =>
        {
            await ListenToAliceAsync(w);
            await w.SetPointsAsync(w.Alice, 100);
            await w.SetPointsAsync(w.Bob, 100);
            await w.ExpectSilenceAsync(async () =>
            {
                await w.Listener.HearAsync(w.Home, w.Alice, "hoppala");
                await w.Listener.HearAsync(w.Home, w.Alice, "hey medik bugün hava çok güzel");
                await w.Listener.HearAsync(w.Home, w.Bob, "hey medik hoppala");
                await Task.Delay(1000);
            }, "talk that is not a command");
            Check.That(!w.Bot.Log.Contains("hava çok güzel"), "The bot wrote what a person said into its log.");
            await StopListeningAsync(w);
        }),
        ("listen: explains what it heard, and why it does not play", async w =>
        {
            await ListenToAliceAsync(w);
            await w.SetPointsAsync(w.Alice, 0);
            await w.ExpectTextAsync(w.Alice, "*listen explain", "I will write here");
            var mark = w.Discord.Mark();
            await w.Listener.HearAsync(w.Home, w.Alice, "hey medik hoppala");
            await Wait.UntilAsync("the explanation", () => w.Discord.ActionsSince(mark).Any(a => a.Text.Contains("I heard: `hoppala`") && a.Text.Contains("enough points")));
            await w.ExpectTextAsync(w.Alice, "*listen explain", "stopped");
            await StopListeningAsync(w);
        }),
        ("listen: a command that is still open does nothing after the person withdraws", async w =>
        {
            await ListenToAliceAsync(w);
            await w.SetPointsAsync(w.Alice, 100);
            await w.ExpectTextAsync(w.Alice, "*listen explain", "I will write here");
            var started = w.Lavalink.Started.Count;
            // Not a perfect match, and the person goes on speaking, so the bot waits.
            await w.Listener.HearAsync(w.Home, w.Alice, "hey medik hopala");
            w.Listener.StartSpeaking(w.Home, w.Alice);
            await Task.Delay(200);
            await w.ExpectThumbsUpAsync(w.Alice, "*listen forget");
            var mark = w.Discord.Mark();
            await Task.Delay(1500);
            Check.Equal(started, w.Lavalink.Started.Count, "Tracks started");
            Check.Equal(0, w.Discord.ActionsSince(mark).Count(), "Messages after the person withdrew");
            await StopListeningAsync(w);
        }),
        ("listen: tries again when the listener could not join", async w =>
        {
            w.Listener.RefuseNextJoin = true;
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
            await w.ExpectThumbsUpAsync(w.Owner, "*listen on");
            await w.ExpectTextAsync(w.Alice, "*listen me", "I listen to you");
            await Wait.UntilAsync("the refused join", () => !w.Listener.RefuseNextJoin, 15);
            await Task.Delay(1500);
            Check.That(w.Listener.Joined is null, "The bot asked again at once.");
            // The person gives up before the next try. The account may be stuck in the channel, so it must be told to leave.
            var leaves = w.Listener.Leaves;
            await w.ExpectThumbsUpAsync(w.Alice, "*listen forget");
            await Wait.UntilAsync("the request to leave", () => w.Listener.Leaves > leaves);
            await w.ExpectThumbsUpAsync(w.Owner, "*listen off");
        }),
        ("listen: a crash of the listener does not stop the bot, and it comes back", async w =>
        {
            await ListenToAliceAsync(w);
            await w.SetPointsAsync(w.Alice, 100);
            w.Listener.Crash();
            await w.PlayAsync(w.Alice, "*play hoppala");
            await Wait.UntilAsync("the listener to come back", () => w.Listener.Joined == World.Voice, 15);
            await w.PlaysLoggedAsync();
            await StopListeningAsync(w);
        }),
        ("listen: the listener gets its own token and none of the bot's secrets", async w =>
        {
            await ListenToAliceAsync(w);
            Check.Equal(FakeListener.Token, w.Listener.ReceivedToken, "Token of the listener");
            Check.Equal("", string.Join(",", w.Listener.Secrets), "Secrets the listener can see");
            await StopListeningAsync(w);
        }),
        ("listen: the listener follows the bot to another channel, and leaves with it", async w =>
        {
            await ListenToAliceAsync(w);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.SecondVoice);
            await Wait.UntilAsync("the listener to leave", () => w.Listener.Joined is null);
            await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.SecondVoice}>");
            await Wait.UntilAsync("the listener to follow", () => w.Listener.Joined == World.SecondVoice);
            await w.Discord.SayAsync(w.Alice, World.Text, "*leave");
            await Wait.UntilAsync("the listener to leave too", () => w.Listener.Joined is null);
            await StopListeningAsync(w);
        }),

        // Joining and leaving
        ("voice: joins the busiest channel, then leaves", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.SecondVoice);
            await LeaveIfJoinedAsync(w);
            await w.Discord.SayAsync(w.Alice, World.Text, "*join");
            await BotIsInAsync(w, World.SecondVoice);
            await w.SettleAsync();
            await w.Discord.SayAsync(w.Alice, World.Text, "*leave");
            await BotIsInAsync(w, null);
        }),
        ("voice: joins a channel by name", async w =>
        {
            await LeaveIfJoinedAsync(w);
            await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
            await BotIsInAsync(w, World.Voice);
        }),
        ("voice: moves when it is asked to join another channel", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
            await BotIsInAsync(w, World.Voice);
            await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.SecondVoice}>");
            await BotIsInAsync(w, World.SecondVoice);
            await w.PlayAsync(w.Alice, "*play zurna iki");
        }),
        ("voice: join without a channel does not leave people for a channel that is just as busy", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.SecondVoice);
            foreach (var channel in new[] { World.Voice, World.SecondVoice })
            {
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{channel}>");
                await BotIsInAsync(w, channel);
                await w.ExpectThumbsUpAsync(w.Alice, "*join");
                await Task.Delay(300);
                await BotIsInAsync(w, channel);
            }

            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
            await w.ExpectThumbsUpAsync(w.Alice, "*join");
            await BotIsInAsync(w, World.Voice);
        }),
        ("voice: leave without being in a channel says so and does not join", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await LeaveIfJoinedAsync(w);
            await w.ExpectTextAsync(w.Alice, "*leave", "Not connected");
            Check.That(!w.Home.VoiceChannelOfUser.ContainsKey(FakeDiscord.Bot.Id), "The bot joined a channel only to leave it.");
        }),

        // Playing
        ("play: by name", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await PlaysAsync(w, w.Alice, "*play hoppala", "hoppala");
        }),
        ("play: the first sound after joining is not cut off", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await LeaveIfJoinedAsync(w);
            var noWait = Builders<BsonDocument>.Filter.Eq("Key", "join_play_settle_ms");
            w.Lavalink.VoiceConnectDelay = TimeSpan.FromMilliseconds(900);
            try
            {
                var track = await w.PlayAsync(w.Alice, "*play hoppala");
                Check.That(track.SinceConnected is not null, "The track started before the voice connection was ready.");

                // A fast connection: on Discord, listeners miss the start of a track that is played right after joining.
                await LeaveIfJoinedAsync(w);
                w.Lavalink.VoiceConnectDelay = TimeSpan.Zero;
                await w.Database.Settings.UpdateOneAsync(noWait, Builders<BsonDocument>.Update.Set("Value", 500));
                track = await w.PlayAsync(w.Alice, "*play hoppala");
                Check.That(track.SinceConnected > TimeSpan.FromMilliseconds(400), $"The track started only {track.SinceConnected} after the connection was up.");

                // Joining and playing at once must stay fast when Lavalink's own update comes late.
                await LeaveIfJoinedAsync(w);
                w.Lavalink.VoiceConnectDelay = TimeSpan.FromMilliseconds(50);
                w.Lavalink.IsUpdateLate = true;
                await w.Database.Settings.UpdateOneAsync(noWait, Builders<BsonDocument>.Update.Set("Value", 0));
                track = await w.PlayAsync(w.Alice, "*play hoppala");
                Check.That(track.SinceConnected < TimeSpan.FromMilliseconds(500), $"The track started {track.SinceConnected} after the connection was up.");
            }
            finally
            {
                w.Lavalink.IsUpdateLate = false;
                w.Lavalink.VoiceConnectDelay = TimeSpan.FromMilliseconds(50);
                await w.Database.Settings.UpdateOneAsync(noWait, Builders<BsonDocument>.Update.Set("Value", 0));
            }
        }),
        ("play: Turkish letters, capitals, typos and aliases", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await PlaysAsync(w, w.Alice, "*play ŞARKI", "şarkı");
            await PlaysAsync(w, w.Alice, "*play IŞIK", "ışık");
            await PlaysAsync(w, w.Alice, "*play hopala", "hoppala");
            await PlaysAsync(w, w.Alice, "*play türkü", "şarkı");
            await PlaysAsync(w, w.Alice, "*play \"zurna iki\"", "zurna iki");
        }),
        ("play: without a name plays a random track", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await WithoutMissingFileAsync(w, async () =>
            {
                var played = new HashSet<string>();
                for (var i = 0; i < 8; i++)
                {
                    played.Add((await w.PlayAsync(w.Alice, "*play")).File);
                }

                Check.That(played.Count > 1, "Eight random plays were all the same track.");
            });
        }),
        ("play: random track from a tag", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            for (var i = 0; i < 4; i++)
            {
                var name = Path.GetFileNameWithoutExtension((await w.PlayAsync(w.Alice, "*play müzik:")).File);
                Check.That(name is "şarkı" or "ışık", $"'{name}' does not have the tag 'müzik'.");
            }
        }),
        ("play: !! repeats the last track", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await PlaysAsync(w, w.Alice, "*play hoppala", "hoppala");
            await PlaysAsync(w, w.Alice, "*play !!", "hoppala");
        }),
        ("play: an unknown name and a missing file both give an answer", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.ExpectTextAsync(w.Alice, "*play qqqqqqqqqq", "No track was found");
            await w.ExpectTextAsync(w.Alice, "*play dosyasız", "does not exist");
        }),
        ("play: works with nobody in voice", async w =>
        {
            await LeaveIfJoinedAsync(w);
            await PlaysAsync(w, w.Alice, "*play hoppala", "hoppala");
        }),
        ("play: costs points, raises the price and is logged", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.SetPointsAsync(w.Alice, 100);
            await PlaysAsync(w, w.Alice, "*play hoppala", "hoppala");
            await PlaysAsync(w, w.Alice, "*play hoppala", "hoppala");
            await w.PlaysLoggedAsync();
            Check.Equal(100 - 10 - 11, await w.PointsAsync(w.Alice), "Points after two plays");
            await w.ExpectTextAsync(w.Alice, "*price hoppala", ": 12");
        }),
        ("play: refused without enough points", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.SetPointsAsync(w.Alice, 5);
            await w.ExpectTextAsync(w.Alice, "*play hoppala", "enough points");
            Check.Equal(5, await w.PointsAsync(w.Alice), "Points after a refused play");
        }),
        ("play: a server outside the list only gets global tracks", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Outside, World.OutsideVoice);
            Check.Equal("adam akıllı", Path.GetFileNameWithoutExtension((await w.PlayAsync(w.Alice, "*play adam", World.OutsideText)).File), "Track");
            var answer = await w.AskInAsync(World.OutsideText, w.Alice, "*play hoppala");
            Check.Contains("No track was found", answer.VisibleText, "Answer for a track that is not global");
        }),
        ("play: a better match that is not global does not hide a global one", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Outside, World.OutsideVoice);
            Check.Equal("zurna iki", Path.GetFileNameWithoutExtension((await w.PlayAsync(w.Alice, "*play zurna bir", World.OutsideText)).File), "Track");
        }),

        // Catalog
        ("catalog: a file that is too large is refused", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "*add dev ses", "too large", new FakeAttachment("clip.wav", Samples.Wav(), 300L * 1024 * 1024));
            Check.That(await w.TrackAsync("dev ses") is null, "The track was added anyway.");
            await w.ExpectTextAsync(w.Alice, "*add dev arsiv", "too large", new FakeAttachment("pack.7z", Samples.HugeSevenZip));
            await w.ExpectThumbsUpAsync(w.Alice, "*add dev ses", new FakeAttachment("clip.wav", Samples.Wav()));
            await w.ExpectThumbsUpAsync(w.Alice, "*delete dev ses");
        }),
        ("catalog: add, play, list and delete a track", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.ExpectThumbsUpAsync(w.Alice, "*add yeni ses", new FakeAttachment("clip.wav", Samples.Wav()));
            Check.That(File.ReadAllBytes(w.InBotFolder("res/yeni ses.wav")).SequenceEqual(Samples.Wav()), "The stored file differs from the upload.");
            await w.ExpectTextAsync(w.Alice, "*add yeni ses", "no attachment");
            var again = await w.AskAsync(w.Alice, "*add yeni ses", new FakeAttachment("clip.wav", Samples.Wav()));
            Check.Contains("already exists", again.VisibleText, "Adding the same name twice");
            await TestDatabase.UntilSearchableAsync(w.Database.Tracks, "yeni ses");
            await PlaysAsync(w, w.Alice, "*play yeni ses", "yeni ses");
            await w.ExpectTextAsync(w.Alice, "*list yeni", "yeni ses");
            await w.ExpectTextAsync(w.Alice, "*news 1", "yeni ses");
            await w.ExpectTextAsync(w.Bob, "*delete yeni ses", "owner");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete yeni ses");
            Check.That(!File.Exists(w.InBotFolder("res/yeni ses.wav")), "The file is still there after *delete.");
        }),
        ("catalog: an upload never replaces a file that is already there", async w =>
        {
            foreach (var (file, command, attachment, track) in new[]
                     {
                         ("res/artik.wav", "*add artik", new FakeAttachment("clip.wav", Samples.Wav()), "artik"),
                         ("res/seven one.wav", "*add arsiv", new FakeAttachment("pack.7z", Samples.SevenZip), "seven one")
                     })
            {
                File.WriteAllText(w.InBotFolder(file), "another track");
                await w.AskAsync(w.Alice, command, attachment);
                Check.Equal("another track", File.ReadAllText(w.InBotFolder(file)), $"Content of {file}");
                var added = w.InBotFolder((await w.TrackAsync(track))!["Path"].AsString);
                Check.That(added != w.InBotFolder(file) && new FileInfo(added).Length > 0, $"The new sound of '{track}' was not stored.");
                await w.ExpectThumbsUpAsync(w.Alice, $"*delete {track}");
                Check.That(File.Exists(w.InBotFolder(file)) && !File.Exists(added), "Deleting the new track removed the wrong file.");
                File.Delete(w.InBotFolder(file));
            }

            await w.ExpectThumbsUpAsync(w.Alice, "*delete seven two");
        }),
        ("catalog: names like .. cannot reach other folders", async w =>
        {
            var before = Directory.GetFiles(w.InBotFolder("res")).Length;
            foreach (var name in new[] { "..", "." })
            {
                await w.ExpectTextAsync(w.Alice, $"*add {name}", "invalid", new FakeAttachment("pack.7z", Samples.SevenZip));
            }

            Check.Equal(before, Directory.GetFiles(w.InBotFolder("res")).Length, "Files in res");
            Check.That(Directory.Exists(w.InBotFolder("img")) && Directory.Exists(w.InBotFolder("temp")), "A folder of the bot is gone.");
        }),
        ("catalog: a 7z archive adds every track, and skips names that exist", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "*add arsiv", "Added 2 sounds.", new FakeAttachment("pack.7z", Samples.SevenZip));
            Check.That(await w.TrackAsync("seven one") is not null && await w.TrackAsync("seven two") is not null, "A track from the archive is missing.");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete seven two");
            File.WriteAllText(w.InBotFolder("res/seven one.wav"), "original");
            await w.ExpectTextAsync(w.Alice, "*add arsiv", "Added 1 sound.", new FakeAttachment("pack.7z", Samples.SevenZip));
            Check.That(await w.TrackAsync("seven two") is not null, "The new track from the second archive is missing.");
            Check.Equal(1L, await w.Database.Tracks.CountDocumentsAsync(new BsonDocument("Name", "seven one")), "Tracks named 'seven one'");
            Check.Equal("original", File.ReadAllText(w.InBotFolder("res/seven one.wav")), "The existing track's file");
            await w.ExpectTextAsync(w.Alice, "*add arsiv", "already exist", new FakeAttachment("pack.7z", Samples.SevenZip));
            Check.Equal(0, Directory.GetFileSystemEntries(w.InBotFolder("temp")).Length, "Leftovers in temp");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete seven one");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete seven two");
        }),
        ("catalog: recents and history show what was played", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await PlaysAsync(w, w.Alice, "*play ışık", "ışık");
            await w.PlaysLoggedAsync();
            await w.ExpectTextAsync(w.Alice, "*recents", "ışık");
            await w.ExpectTextAsync(w.Alice, "*history", "ışık");
        }),
        ("catalog: tag a track, and cancel tagging with x", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "*tag hoppala", "Which tag");
            await ThinkAsync();
            var mark = w.Discord.Mark();
            await w.Discord.SayAsync(w.Alice, World.Text, "komik");
            await Wait.UntilAsync("the tag to be confirmed", () => w.Discord.ActionsSince(mark).Any(a => a.Text.Contains("Added tag komik")));
            await w.ExpectTextAsync(w.Alice, "*list komik:", "hoppala");
            await w.ExpectTextAsync(w.Alice, "*tag hoppala", "Which tag");
            await ThinkAsync();
            mark = w.Discord.Mark();
            await w.Discord.SayAsync(w.Alice, World.Text, "x");
            await Wait.UntilAsync("tagging to be cancelled", () => w.Discord.ActionsSince(mark).Count > 0, 3);
            Check.Equal(1, (await w.TrackAsync("hoppala"))!["Tags"].AsBsonArray.Count, "Number of tags");
        }),

        // Images
        ("images: small images are stored as they are, sent back and deleted", async w =>
        {
            var png = Samples.Png(40);
            await w.ExpectThumbsUpAsync(w.Alice, "*image add kedi", new FakeAttachment("cat.png", png));
            Check.That(File.ReadAllBytes(w.InBotFolder("img/kedi.png")).SequenceEqual(png), "The stored image differs from the upload.");
            await TestDatabase.UntilSearchableAsync(w.Database.Images, "kedi");
            var answer = await w.AskAsync(w.Alice, "*image send kedi");
            Check.That(answer.Files is [var file] && file.Content.SequenceEqual(png), "The bot did not send the image back.");
            await DeleteImageAsync(w, "kedi");
            Check.That(!File.Exists(w.InBotFolder("img/kedi.png")), "The image file is still there after *image delete.");
        }),
        ("images: a large image becomes WebP and keeps its dotted name", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Alice, "*image add mb.test", new FakeAttachment("big.png", Samples.Png(500)));
            var webp = File.ReadAllBytes(w.InBotFolder("img/mb.test.webp"));
            Check.Equal("WEBP", System.Text.Encoding.ASCII.GetString(webp, 8, 4), "File format");
            Check.Equal(webp.Length - 8, BitConverter.ToInt32(webp, 4), "Size in the WebP header (the file is complete)");
            Check.That(!File.Exists(w.InBotFolder("img/mb.test.png")) && !File.Exists(w.InBotFolder("img/mb.webp")), "An extra image file was left behind.");
            await DeleteImageAsync(w, "mb.test");
        }),
        ("images: large GIF and WebP files are kept as they are", async w =>
        {
            foreach (var (name, extension, start) in new[] { ("gifli", ".gif", "GIF89a"), ("webpli", ".webp", "RIFF0000WEBP") })
            {
                var content = Samples.Opaque(start, 600 * 1024);
                await w.ExpectThumbsUpAsync(w.Alice, $"*image add {name}", new FakeAttachment("big" + extension, content));
                Check.That(File.ReadAllBytes(w.InBotFolder($"img/{name}{extension}")).SequenceEqual(content), $"The {extension} file was changed.");
                await DeleteImageAsync(w, name);
            }
        }),
        ("images: a failed download leaves the files alone", async w =>
        {
            // The file exists, but no image uses it.
            var path = w.InBotFolder("img/eski.png");
            File.WriteAllText(path, "old");
            var filesBefore = Directory.GetFiles(w.InBotFolder("img")).Order().ToArray();
            await w.ExpectTextAsync(w.Alice, "*image add eski", "too large", new FakeAttachment("a.png", Samples.Png(10), 300L * 1024 * 1024));
            Check.Equal("old", File.ReadAllText(path), "Content of the existing file");
            Check.That(Directory.GetFiles(w.InBotFolder("img")).Order().SequenceEqual(filesBefore), "A partial file was left behind.");
            await w.ExpectThumbsUpAsync(w.Alice, "*image add eski", new FakeAttachment("a.png", Samples.Png(10)));
            await DeleteImageAsync(w, "eski");
        }),
        ("images: send without a name picks a random one", async w =>
        {
            for (var i = 0; i < 4; i++)
            {
                await w.ExpectThumbsUpAsync(w.Alice, $"*image add resim{i}", new FakeAttachment("a.png", Samples.Png(10 + i)));
            }

            var sizes = new HashSet<int>();
            for (var i = 0; i < 12; i++)
            {
                sizes.Add((await w.AskAsync(w.Alice, "*image send")).Files.Single().Content.Length);
            }

            Check.That(sizes.Count > 1, "Twelve random images were all the same one.");
            for (var i = 0; i < 4; i++)
            {
                await DeleteImageAsync(w, $"resim{i}");
            }
        }),

        // Points, mutes, settings
        ("points: two people in voice earn points, one alone does not", async w =>
        {
            await w.SetPointsAsync(w.Alice, 0);
            await w.SetPointsAsync(w.Bob, 0);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await Task.Delay(1200);
            await w.ExpectTextAsync(w.Alice, "*balance", "You have 0 points");
            await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
            await Task.Delay(2200);
            await w.Discord.MoveAsync(w.Bob, w.Home, null);
            await w.SettleAsync();
            var (alice, bob) = (await w.PointsAsync(w.Alice), await w.PointsAsync(w.Bob));
            Check.That(alice is 2 or 3 && bob is 2 or 3, $"After about 2 seconds together: Alice has {alice} and Bob has {bob}.");
        }),
        ("points: asking for the balance many times at once pays once", async w =>
        {
            await w.SetPointsAsync(w.Alice, 0);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
            await Task.Delay(2200);
            await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => w.GetJsonAsync("/User/@me/Balance", w.Alice)));
            var alice = await w.PointsAsync(w.Alice);
            Check.That(alice is 2 or 3, $"After about 2 seconds in voice, Alice has {alice} points.");
        }),
        ("points: moving to another channel together keeps counting once", async w =>
        {
            await w.SetPointsAsync(w.Alice, 0);
            await w.SetPointsAsync(w.Bob, 0);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
            await Task.Delay(1100);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.SecondVoice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.SecondVoice);
            await Task.Delay(1100);
            await w.Discord.MoveAsync(w.Alice, w.Home, null);
            await w.SettleAsync();
            var (alice, bob) = (await w.PointsAsync(w.Alice), await w.PointsAsync(w.Bob));
            Check.That(alice is 2 or 3 && bob is 2 or 3, $"After 1 + 1 seconds together: Alice has {alice} and Bob has {bob}.");
        }),
        ("points: changing the minimum number of users applies at once", async w =>
        {
            await w.SetPointsAsync(w.Alice, 0);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.ExpectThumbsUpAsync(w.Owner, "*setting set min_number_of_users_needed_to_earn_points 1");
            try
            {
                await Task.Delay(1200);
                await w.Discord.MoveAsync(w.Alice, w.Home, null);
                await w.SettleAsync();
                Check.That(await w.PointsAsync(w.Alice) >= 1, "Alice earned nothing with a minimum of one user.");
            }
            finally
            {
                await w.ExpectThumbsUpAsync(w.Owner, "*setting set min_number_of_users_needed_to_earn_points 2");
            }
        }),
        ("mute: a vote mutes, also when an older mute has ended", async w =>
        {
            // Bob has never been muted. The owner has a mute that ended five hours ago.
            await w.Database.Mutes.InsertOneAsync(new BsonDocument { { "_id", (long)w.Owner.Id }, { "EndDateTime", DateTime.UtcNow.AddHours(-5) } });
            foreach (var user in new[] { w.Alice, w.Bob, w.Owner })
            {
                await w.Discord.MoveAsync(user, w.Home, World.Voice);
            }

            await w.SettleAsync();
            // Each vote takes 20 seconds, because that is how long the bot collects reactions. Run both at once.
            await Task.WhenAll(MuteAsync(w, w.Bob, w.Owner), MuteAsync(w, w.Owner, w.Bob));
            await w.SettleAsync();
            await w.ExpectTextAsync(w.Bob, "*play hoppala", "muted");
            await w.ExpectTextAsync(w.Owner, "*play hoppala", "muted");
        }),
        ("settings: set, get, list and delete", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*setting set deneme değer");
            await w.ExpectTextAsync(w.Owner, "*setting get deneme", "değer");
            await w.ExpectThumbsUpAsync(w.Owner, "*setting set ikinci 1");
            await w.ExpectThumbsUpAsync(w.Owner, "*setting set ikinci 2");
            await w.ExpectTextAsync(w.Owner, "*setting get ikinci", "value: 2");
            await w.ExpectThumbsUpAsync(w.Owner, "*setting delete ikinci");
            await w.ExpectTextAsync(w.Owner, "*setting get", "default_score");
            await w.ExpectThumbsUpAsync(w.Owner, "*setting delete deneme");
            await w.ExpectTextAsync(w.Owner, "*setting get deneme", "does not exist");
        }),

        ..ChatScenarios.All,

        // Web API
        ("api: needs a login", async w =>
        {
            foreach (var path in new[] { "/Audio", "/Audio/Search?q=a", "/User/@me/Balance", $"/Audio/Play/{w.Home.Id}?audioNameOrId=hoppala",
                         $"/Audio/JoinGuild/{w.Home.Id}", $"/Audio/JoinChannel/{World.Voice}", $"/Audio/Leave/{w.Home.Id}" })
            {
                using var response = await w.CallApiAsync(HttpMethod.Get, path, null);
                Check.Equal(HttpStatusCode.Unauthorized, response.StatusCode, $"GET {path} without a login");
            }
        }),
        ("api: lists, searches and plays tracks", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            var all = (await w.GetJsonAsync("/Audio", w.Alice)).AsArray();
            Check.Equal(await w.Database.Tracks.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty), all.Count, "Number of tracks");
            var found = (await w.GetJsonAsync("/Audio/Search?q=hoppala", w.Alice)).AsArray();
            Check.Equal("hoppala", found[0]!["name"]!.ToString(), "First search result");
            var started = w.Lavalink.Started.Count;
            await w.GetJsonAsync($"/Audio/Play/{w.Home.Id}?audioNameOrId={found[0]!["id"]}&searchById=true", w.Alice);
            Check.Equal("hoppala", Path.GetFileNameWithoutExtension(w.Lavalink.Started[started].File), "Track");
        }),
        ("api: a refused play is an answer, not a server error", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.SetPointsAsync(w.Alice, 0);
            using var poor = await w.CallApiAsync(HttpMethod.Get, $"/Audio/Play/{w.Home.Id}?audioNameOrId=hoppala", w.Alice);
            Check.Equal(HttpStatusCode.Forbidden, poor.StatusCode, "Without enough points");
            Check.That((await poor.Content.ReadAsStringAsync()).Contains("point"), "The answer does not mention points.");
            using var stranger = await w.CallApiAsync(HttpMethod.Get, $"/Audio/Play/{w.Home.Id}?audioNameOrId=hoppala", w.NewUser("stranger"));
            Check.Equal(HttpStatusCode.Forbidden, stranger.StatusCode, "For someone who is not in the server");
            Check.That((await stranger.Content.ReadAsStringAsync()).Contains("member"), "The answer does not mention membership.");
        }),
        ("api: downloads a track, and 304 when it did not change", async w =>
        {
            var id = (await w.TrackAsync("hoppala"))!["_id"];
            using var download = await w.CallApiAsync(HttpMethod.Get, $"/Audio/{id}", w.Alice);
            Check.Equal(HttpStatusCode.OK, download.StatusCode, "Download");
            Check.That((await download.Content.ReadAsByteArrayAsync()).SequenceEqual(Samples.Wav()), "The download differs from the track.");
            using var cached = await w.CallApiAsync(HttpMethod.Get, $"/Audio/{id}", w.Alice, r => r.Headers.IfModifiedSince = download.Content.Headers.LastModified);
            Check.Equal(HttpStatusCode.NotModified, cached.StatusCode, "Second download");
        }),
        ("api: a share link opens its own sound and nothing else", async w =>
        {
            var id = (await w.TrackAsync("hoppala"))!["_id"];
            var otherId = (await w.Database.Tracks.Find(Builders<BsonDocument>.Filter.Ne("_id", id)).FirstAsync())["_id"];
            using var shared = await w.CallApiAsync(HttpMethod.Get, $"/Audio/{id}/ShareToken", w.Alice);
            Check.Equal(HttpStatusCode.OK, shared.StatusCode, "Getting a share link");
            var token = await shared.Content.ReadAsStringAsync();
            foreach (var (method, path, expected) in new[]
                     {
                         (HttpMethod.Get, $"/Audio/{id}", HttpStatusCode.OK),
                         (HttpMethod.Head, $"/Audio/{id}", HttpStatusCode.OK),
                         (HttpMethod.Get, $"/Audio/{otherId}", HttpStatusCode.Forbidden),
                         (HttpMethod.Get, "/Audio", HttpStatusCode.Forbidden),
                         (HttpMethod.Get, "/User/@me/Balance", HttpStatusCode.Forbidden),
                         (HttpMethod.Get, "/Auth/TemporaryToken", HttpStatusCode.Forbidden),
                         (HttpMethod.Get, $"/Audio/{otherId}/ShareToken", HttpStatusCode.Forbidden),
                         (HttpMethod.Get, $"/Audio/Play/{w.Home.Id}", HttpStatusCode.Forbidden)
                     })
            {
                using var response = await w.CallApiAsync(method, $"{path}?token={token}&audioNameOrId=hoppala", null);
                Check.Equal(expected, response.StatusCode, $"{method} {path} with a share link");
            }

            using var anonymous = await w.CallApiAsync(HttpMethod.Get, $"/Audio/{id}", null);
            Check.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode, "Without the token");
            using var missing = await w.CallApiAsync(HttpMethod.Get, $"/Audio/{ObjectId.GenerateNewId()}/ShareToken", w.Alice);
            Check.Equal(HttpStatusCode.NotFound, missing.StatusCode, "Sharing a track that does not exist");
        }),
        ("api: other websites and links can't play sounds", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            var play = $"/Audio/Play/{w.Home.Id}?audioNameOrId=hoppala";
            foreach (var (what, path, site, mode, origin, expected) in new[]
                     {
                         ("The web UI", play, "same-site", "cors", "https://medicbot.comaristan.com", HttpStatusCode.OK),
                         ("The web UI in development", play, "cross-site", "cors", "https://127.0.0.1:3000", HttpStatusCode.OK),
                         ("Another website", play, "cross-site", "no-cors", "", HttpStatusCode.Forbidden),
                         ("A form on another website", play, "cross-site", "cors", "https://example.com", HttpStatusCode.Forbidden),
                         ("An old browser on another website", play, "", "", "https://example.com", HttpStatusCode.Forbidden),
                         ("A clicked link", play, "none", "navigate", "", HttpStatusCode.Forbidden),
                         ("A clicked link to *leave", $"/Audio/Leave/{w.Home.Id}", "none", "navigate", "", HttpStatusCode.Forbidden),
                         ("A program", play, "", "", "", HttpStatusCode.OK)
                     })
            {
                using var response = await w.CallApiAsync(HttpMethod.Get, path, w.Alice, r =>
                {
                    foreach (var (name, value) in new[] { ("Sec-Fetch-Site", site), ("Sec-Fetch-Mode", mode), ("Origin", origin) }.Where(h => h.Item2 != ""))
                    {
                        r.Headers.Add(name, value);
                    }
                });
                Check.Equal(expected, response.StatusCode, what);
            }
        }),
        ("api: a temporary token works, but can't get another one", async w =>
        {
            using var first = await w.CallApiAsync(HttpMethod.Get, "/Auth/TemporaryToken", w.Alice);
            Check.Equal(HttpStatusCode.OK, first.StatusCode, "Getting a temporary token");
            var token = await first.Content.ReadAsStringAsync();
            using var balance = await w.CallApiAsync(HttpMethod.Get, $"/User/@me/Balance?token={token}", null);
            Check.Equal(HttpStatusCode.OK, balance.StatusCode, "Using it");
            using var second = await w.CallApiAsync(HttpMethod.Get, $"/Auth/TemporaryToken?token={token}", null);
            Check.Equal(HttpStatusCode.Forbidden, second.StatusCode, "Getting another one with it");
        }),
        ("api: a member the bot has not seen yet can play", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            var offline = w.NewUser("offline");
            w.Home.Members.Add(offline);
            try
            {
                await w.SetPointsAsync(offline, 100_000);
                using var response = await w.CallApiAsync(HttpMethod.Get, $"/Audio/Play/{w.Home.Id}?audioNameOrId=hoppala", offline);
                Check.Equal(HttpStatusCode.OK, response.StatusCode, "Play by a member who is missing in the cache");
            }
            finally
            {
                w.Home.Members.Remove(offline);
            }
        }),
        ("api: favorites and balance", async w =>
        {
            var id = (await w.TrackAsync("hoppala"))!["_id"].ToString()!;
            using (await w.CallApiAsync(HttpMethod.Post, $"/User/@me/Favorites/{id}", w.Alice))
            {
            }

            await Wait.UntilAsync("the favorite to be saved", TimeSpan.FromSeconds(3), async () =>
                (await w.GetJsonAsync("/User/@me/Favorites", w.Alice)).AsArray().Any(f => f!.ToString() == id));
            using (await w.CallApiAsync(HttpMethod.Delete, $"/User/@me/Favorites/{id}", w.Alice))
            {
            }

            await Wait.UntilAsync("the favorite to be removed", TimeSpan.FromSeconds(3), async () =>
                (await w.GetJsonAsync("/User/@me/Favorites", w.Alice)).AsArray().Count == 0);
            await w.SetPointsAsync(w.Alice, 123);
            Check.Equal(123, (int)(await w.GetJsonAsync("/User/@me/Balance", w.Alice)), "Balance");
        }),
        ("api: the Swagger description is generated", async w =>
        {
            var document = await w.GetJsonAsync("/swagger/v1/swagger.json", w.Alice);
            Check.That(document["paths"] is JsonObject { Count: > 10 }, "The Swagger document has hardly any paths.");
        }),

        ..WebScenarios.All,

        // Going down and coming back
        ("connection: works again after the gateway connection drops", async w =>
        {
            var connections = w.Discord.Identifies + w.Discord.Resumes;
            w.Discord.DropConnection();
            await Wait.UntilAsync("the bot to reconnect", () => w.Discord.Identifies + w.Discord.Resumes > connections && w.Discord.IsConnected, 20);
            await Task.Delay(300);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await PlaysAsync(w, w.Alice, "*play hoppala", "hoppala");
        }),
        ("connection: people who left during a long gap stop earning points", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
            await w.SettleAsync();
            var identifies = w.Discord.Identifies;
            w.Discord.RefuseNextResume = true;
            w.Discord.DropConnection();
            w.Home.VoiceChannelOfUser.TryRemove(w.Alice.Id, out _);
            w.Home.VoiceChannelOfUser.TryRemove(w.Bob.Id, out _);
            await Wait.UntilAsync("the bot to start a new session", () => w.Discord.Identifies > identifies && w.Discord.IsConnected, 20);
            await Task.Delay(1000);
            await w.GetJsonAsync("/User/@me/Balance", w.Alice);
            var before = await w.PointsAsync(w.Alice);
            await Task.Delay(2200);
            await w.GetJsonAsync("/User/@me/Balance", w.Alice);
            Check.Equal(before, await w.PointsAsync(w.Alice), "Points of someone who left while the bot was not connected");
        }),
        ("connection: starts although Discord fails at first, and stops cleanly without Lavalink", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*shutdown");
            await w.Bot.WaitForExitAsync(TimeSpan.FromSeconds(10));
            w.Discord.FailingCalls = 1;
            w.Lavalink.IsDown = true;
            await w.StartBotAsync();
            Check.Equal(0, w.Discord.FailingCalls, "Failing calls left");
            await w.ExpectThumbsUpAsync(w.Owner, "*shutdown");
            Check.Equal(0, await w.Bot.WaitForExitAsync(TimeSpan.FromSeconds(20)) ?? -1, "Exit code without Lavalink");
            w.Lavalink.IsDown = false;
            await w.StartBotAsync();
        }),
        ("connection: shutdown pays people in voice and ends cleanly, and a restarted bot counts them again", async w =>
        {
            await w.SetPointsAsync(w.Alice, 0);
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
            await Task.Delay(1200);
            await w.ExpectThumbsUpAsync(w.Owner, "*shutdown");
            Check.Equal(0, await w.Bot.WaitForExitAsync(TimeSpan.FromSeconds(10)) ?? -1, "Exit code after *shutdown");
            Check.That(await w.PointsAsync(w.Alice) is 1 or 2, $"After about 1 second in voice and a shutdown, Alice has {await w.PointsAsync(w.Alice)} points.");
            w.Home.VoiceChannelOfUser.TryRemove(FakeDiscord.Bot.Id, out _);
            w.Home.VoiceChannelOfUser[w.Alice.Id] = World.Voice;
            w.Home.VoiceChannelOfUser[w.Bob.Id] = World.Voice;
            await w.SetPointsAsync(w.Alice, 0);
            await w.StartBotAsync();
            await Task.Delay(1200);
            await w.Discord.MoveAsync(w.Alice, w.Home, null);
            await w.SettleAsync();
            Check.That(await w.PointsAsync(w.Alice) >= 1, "Alice was in voice when the bot started, but earned nothing.");
        }),

        ..Extras
    ];

    private static async Task PlaysAsync(World w, FakeUser user, string command, string expected)
    {
        var track = await w.PlayAsync(user, command);
        Check.Equal(expected, Path.GetFileNameWithoutExtension(track.File), $"Track for '{command}'");
    }

    private static Task BotIsInAsync(World w, ulong? channel)
    {
        return Wait.UntilAsync(channel is null ? "the bot to leave voice" : $"the bot to join channel {channel}",
            () => (w.Home.VoiceChannelOfUser.TryGetValue(FakeDiscord.Bot.Id, out var current) ? current : (ulong?)null) == channel);
    }

    private static async Task ListenToAliceAsync(World w)
    {
        await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
        await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
        await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
        await w.ExpectThumbsUpAsync(w.Owner, "*listen on");
        await w.ExpectTextAsync(w.Alice, "*listen me", "I listen to you");
        await Wait.UntilAsync("the listener to join", () => w.Listener.Joined == World.Voice, 15);
    }

    private static async Task StopListeningAsync(World w)
    {
        await w.ExpectThumbsUpAsync(w.Alice, "*listen forget");
        await w.ExpectThumbsUpAsync(w.Owner, "*listen off");
        await Wait.UntilAsync("the listener to leave", () => w.Listener.Joined is null);
    }

    internal static async Task LeaveIfJoinedAsync(World w)
    {
        if (w.Home.VoiceChannelOfUser.ContainsKey(FakeDiscord.Bot.Id))
        {
            await w.Discord.SayAsync(w.Alice, World.Text, "*leave");
            await BotIsInAsync(w, null);
            await w.SettleAsync();
        }
    }

    private static async Task DeleteImageAsync(World w, string name)
    {
        var question = await w.AskAsync(w.Alice, $"*image delete {name}");
        Check.Contains("Are you sure", question.VisibleText, $"Answer to '*image delete {name}'");
        await ThinkAsync();
        var mark = w.Discord.Mark();
        await w.Discord.SayAsync(w.Alice, World.Text, "Y");
        await Wait.UntilAsync($"image {name} to be deleted", () => w.Discord.ActionsSince(mark).Count > 0);
        Check.Equal(0L, await w.Database.Images.CountDocumentsAsync(new BsonDocument("Name", name)), $"Images named {name}");
    }

    private static async Task MuteAsync(World w, FakeUser target, FakeUser secondVoter)
    {
        var mark = w.Discord.Mark();
        await w.Discord.SayAsync(w.Alice, World.Text, $"*mute <@{target.Id}> 5");
        BotAction? poll = null;
        await Wait.UntilAsync("the mute vote to start",
            () => (poll = w.Discord.ActionsSince(mark).Find(a => a.Text.StartsWith("Mute ") && a.Text.Contains($"{target.Id}>"))) is not null);
        Check.Contains("Need 2/3 votes", poll!.Text, "Mute vote");
        await ThinkAsync();
        await w.Discord.ReactAsync(w.Alice, w.Home, World.Text, poll.MessageId, "👍");
        await w.Discord.ReactAsync(secondVoter, w.Home, World.Text, poll.MessageId, "👍");
        await Wait.UntilAsync("the vote to mute the user",
            () => w.Discord.ActionsSince(mark).Any(a => a.Text.Contains($"{target.Id}> you have been muted")), 25);
    }

    /// <summary>The bot starts to listen for a follow-up just after its question arrives. People are never that fast.</summary>
    private static Task ThinkAsync() => Task.Delay(200);

    private static async Task WithoutMissingFileAsync(World w, Func<Task> action)
    {
        File.WriteAllBytes(w.InBotFolder("res/dosyasız.wav"), Samples.Wav());
        try
        {
            await action();
        }
        finally
        {
            File.Delete(w.InBotFolder("res/dosyasız.wav"));
        }
    }
}
