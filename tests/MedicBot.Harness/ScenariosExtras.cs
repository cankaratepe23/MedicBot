using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MedicBot.Harness;

/// <summary>Leaving empty channels, intros and sound effects.</summary>
public static partial class Scenarios
{
    // A property, because fields of a class in two files have no fixed order.
    private static (string Name, Func<World, Task> Run)[] Extras =>
    [
        // Leaving empty channels
        ("extras: leaves when only bots are left, but not at once", async w =>
        {
            await WithSettingAsync(w, "leave_when_alone_seconds", 2, async () =>
            {
                foreach (var user in new[] { w.Alice, w.Bob, w.OtherBot })
                {
                    await w.Discord.MoveAsync(user, w.Home, World.Voice);
                }

                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
                await w.Discord.MoveAsync(w.Alice, w.Home, null);
                await Task.Delay(3500);
                await BotIsInAsync(w, World.Voice);
                // Going to another channel leaves the bot alone too.
                await w.Discord.MoveAsync(w.Bob, w.Home, World.SecondVoice);
                await StaysInAsync(w, World.Voice, 1500);
                await BotIsInAsync(w, null);
                // It is not gone for good.
                await w.SetPointsAsync(w.Bob, 100);
                await PlaysAsync(w, w.Bob, "*play hoppala", "hoppala");
                await BotIsInAsync(w, World.SecondVoice);
            });
        }),
        ("extras: stays when somebody comes back in time", async w =>
        {
            await WithSettingAsync(w, "leave_when_alone_seconds", 2, async () =>
            {
                await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
                for (var i = 0; i < 2; i++)
                {
                    await w.Discord.MoveAsync(w.Alice, w.Home, null);
                    await Task.Delay(1400);
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                    await StaysInAsync(w, World.Voice, 1400);
                }
            });
        }),
        ("extras: leaves an empty channel it was called or moved into", async w =>
        {
            await WithSettingAsync(w, "leave_when_alone_seconds", 1, async () =>
            {
                await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                await LeaveIfJoinedAsync(w);
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.SecondVoice}>");
                await BotIsInAsync(w, World.SecondVoice);
                await BotIsInAsync(w, null);
                await w.ExpectThumbsUpAsync(w.Alice, "*join");
                await StaysInAsync(w, World.Voice, 2500);
                await w.Discord.MoveAsync(FakeDiscord.Bot, w.Home, World.SecondVoice);
                await BotIsInAsync(w, null);
            });
        }),
        ("extras: leaves when people left while the bot had no connection", async w =>
        {
            await WithSettingAsync(w, "leave_when_alone_seconds", 1, async () =>
            {
                await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
                await BotIsInAsync(w, World.Voice);
                var identifies = w.Discord.Identifies;
                w.Discord.RefuseNextResume = true;
                w.Discord.DropConnection();
                w.Home.VoiceChannelOfUser.TryRemove(w.Alice.Id, out _);
                await Wait.UntilAsync("the bot to start a new session", () => w.Discord.Identifies > identifies && w.Discord.IsConnected, 20);
                await BotIsInAsync(w, null);
            });
        }),
        ("extras: leaves when people left during an outage of the server", async w =>
        {
            await WithSettingAsync(w, "leave_when_alone_seconds", 1, async () =>
            {
                await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
                await BotIsInAsync(w, World.Voice);
                foreach (var user in new[] { w.Alice, w.Bob })
                {
                    await w.Discord.TakeDownAsync(w.Home);
                    await Task.Delay(300);
                    w.Home.VoiceChannelOfUser.TryRemove(user.Id, out _);
                    await w.Discord.BringBackAsync(w.Home);
                    if (user == w.Alice)
                    {
                        // Bob is still there.
                        await StaysInAsync(w, World.Voice, 2500);
                    }
                }

                await BotIsInAsync(w, null);
            });
        }),
        ("extras: leaves without Lavalink too, by itself and by command", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                w.Lavalink.IsDown = true;
                try
                {
                    await w.StartBotAsync();
                    await WithSettingAsync(w, "leave_when_alone_seconds", 1, async () =>
                    {
                        // Comes for the intro, which it cannot play.
                        await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                        await BotIsInAsync(w, World.Voice);
                        await w.Discord.MoveAsync(w.Alice, w.Home, null);
                        await BotIsInAsync(w, null);
                    });
                    await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
                    await w.Discord.SayAsync(w.Bob, World.Text, "*join");
                    await BotIsInAsync(w, World.Voice);
                    await w.Discord.SayAsync(w.Bob, World.Text, "*leave");
                    await BotIsInAsync(w, null);
                }
                finally
                {
                    w.Lavalink.IsDown = false;
                    await w.StartBotAsync();
                }
            });
        }),
        ("extras: 0 seconds means that it never leaves by itself", async w =>
        {
            await WithSettingAsync(w, "leave_when_alone_seconds", 0, async () =>
            {
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
                await BotIsInAsync(w, World.Voice);
                await StaysInAsync(w, World.Voice, 2500);
            });
            await w.ExpectThumbsUpAsync(w.Owner, "*setting set leave_when_alone_seconds 1");
            await BotIsInAsync(w, null);
            await w.ExpectThumbsUpAsync(w.Owner, "*setting delete leave_when_alone_seconds");
        }),
        ("extras: leaving by command while it is alone works as always", async w =>
        {
            await WithSettingAsync(w, "leave_when_alone_seconds", 2, async () =>
            {
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
                await BotIsInAsync(w, World.Voice);
                await Task.Delay(1200);
                await w.ExpectSilenceAsync(async () =>
                {
                    await w.Discord.SayAsync(w.Alice, World.Text, "*leave");
                    await BotIsInAsync(w, null);
                }, "*leave");
                // The time starts again after coming back.
                await w.ExpectThumbsUpAsync(w.Alice, $"*join <#{World.Voice}>");
                await BotIsInAsync(w, World.Voice);
                await StaysInAsync(w, World.Voice, 1500);
                await BotIsInAsync(w, null);
                await w.ExpectTextAsync(w.Alice, "*leave", "Not connected");
            });
        }),
        ("extras: the voice listener leaves together with the bot", async w =>
        {
            await ListenToAliceAsync(w);
            await WithSettingAsync(w, "leave_when_alone_seconds", 1, async () =>
            {
                await w.Discord.MoveAsync(w.Alice, w.Home, null);
                await w.Discord.MoveAsync(w.Bob, w.Home, null);
                await BotIsInAsync(w, null);
                await Wait.UntilAsync("the listener to leave too", () => w.Listener.Joined is null);
            });
            await ListenToAliceAsync(w);
            await StopListeningAsync(w);
        }),

        // Intros
        ("extras: choose, show and remove an intro", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "*intro", "no intro");
            await w.ExpectTextAsync(w.Alice, "*intro zurna iki", "`zurna iki`. Intros are still off");
            await w.ExpectTextAsync(w.Alice, "*intro", "`zurna iki`");
            await w.ExpectTextAsync(w.Bob, "*intro", "no intro");
            await w.ExpectTextAsync(w.Alice, "*intro qqqqqqqqqq", "No track was found");
            await w.ExpectTextAsync(w.Alice, "*intro dosyasız", "does not exist");
            w.Lavalink.Lengths["şarkı"] = TimeSpan.FromSeconds(16);
            w.Lavalink.Lengths["ışık"] = TimeSpan.MaxValue;
            await w.ExpectTextAsync(w.Alice, "*intro şarkı", "too long");
            await w.ExpectTextAsync(w.Alice, "*intro", "`zurna iki`");
            // Not known, so there is no reason to refuse it.
            await w.ExpectTextAsync(w.Alice, "*intro ışık", "`ışık`");
            // Somebody replaced the files.
            w.Lavalink.Lengths["şarkı"] = TimeSpan.FromSeconds(1);
            w.Lavalink.Lengths["ışık"] = TimeSpan.FromSeconds(16);
            await w.ExpectTextAsync(w.Alice, "*intro şarkı", "now `şarkı`");
            await w.ExpectTextAsync(w.Alice, "*intro ışık", "too long");
            w.Lavalink.Lengths.Clear();
            // A name that only members of the home server may see.
            var outside = await w.AskInAsync(World.OutsideText, w.Alice, "*intro");
            Check.Contains("can't be played in this server", outside.VisibleText, "Answer in the other server");
            await w.ExpectThumbsUpAsync(w.Alice, "*intro off");
            await w.ExpectTextAsync(w.Alice, "*intro", "no intro");
        }),
        ("extras: an intro that was deleted says so, and its name pings nobody", async w =>
        {
            File.WriteAllBytes(w.InBotFolder("res/@everyone.wav"), Samples.Wav());
            await w.InsertTrackAsync("@everyone", [], [], false);
            await w.ExpectTextAsync(w.Alice, "*intro \"@everyone\"", "@everyone");
            var answer = await w.AskAsync(w.Alice, "*intro");
            Check.Contains("@everyone", answer.Text, "Answer");
            Check.Equal("[]", answer.Payload!["allowed_mentions"]?["parse"]?.ToJsonString() ?? "", "What the answer may ping");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete @everyone");
            await w.ExpectTextAsync(w.Alice, "*intro", "was deleted");
            await w.ExpectThumbsUpAsync(w.Alice, "*intro off");
        }),
        ("extras: intros are off until somebody who manages the server turns them on", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "*intros", "**off**");
            await w.ExpectTextAsync(w.Alice, "*intros on", "permission");
            await w.ExpectTextAsync(w.Alice, "*intro zurna iki", "zurna iki");
            await LeaveIfJoinedAsync(w);
            await WithSettingAsync(w, "intro_delay_ms", 100, async () =>
            {
                await ExpectNoIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "an intro in a server where they are off");
                Check.That(!w.Home.VoiceChannelOfUser.ContainsKey(FakeDiscord.Bot.Id), "The bot joined although intros are off.");
            });
            await w.ExpectThumbsUpAsync(w.Owner, "*intros on");
            await w.ExpectTextAsync(w.Alice, "*intros", "**on**");
            await w.ExpectTextAsync(w.Alice, "*intros off", "permission");
            await w.ExpectThumbsUpAsync(w.Owner, "*intros off");
            await w.ExpectTextAsync(w.Alice, "*intros", "**off**");
            await w.ExpectThumbsUpAsync(w.Alice, "*intro off");
        }),
        ("extras: an intro plays about a second after joining, and the bot comes for it", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await w.Database.Settings.DeleteManyAsync(new BsonDocument("Key", "intro_delay_ms"));
                var watch = Stopwatch.StartNew();
                var intro = await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "zurna iki");
                Check.That(watch.ElapsedMilliseconds is > 950 and < 2500, $"The intro started after {watch.ElapsedMilliseconds} ms.");
                Check.That(intro.SinceConnected is not null, "The intro started before the voice connection was ready.");
                await BotIsInAsync(w, World.Voice);
            });
        }),
        ("extras: an intro is free and leaves no trace", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await w.SetPointsAsync(w.Alice, 0);
                await w.SetPointsAsync(w.Bob, 100);
                var logged = await w.Database.PlaybackLogs.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);
                await w.Discord.MoveAsync(w.Bob, w.Home, World.Voice);
                await w.ExpectThumbsUpAsync(w.Bob, $"*join <#{World.Voice}>");
                await PlaysAsync(w, w.Bob, "*play hoppala", "hoppala");
                await Task.Delay(300);
                await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "zurna iki");
                await Task.Delay(300);
                Check.That(await w.PointsAsync(w.Alice) >= 0, "The intro cost points.");
                Check.Equal(0, (await w.TrackAsync("zurna iki"))!["Price"].ToInt32(), "Price of the track");
                Check.Equal(logged + 1, await w.Database.PlaybackLogs.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty), "Logged plays");
                await PlaysAsync(w, w.Bob, "*play !!", "hoppala");
            });
        }),
        ("extras: moving and muting yourself do not play an intro", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "zurna iki");
                await Task.Delay(300);
                await ExpectNoIntroAsync(w, async () =>
                {
                    await w.Discord.SetMicrophoneAsync(w.Alice, w.Home, true);
                    await w.Discord.SetMicrophoneAsync(w.Alice, w.Home, false);
                }, "muting");
                await ExpectNoIntroAsync(w, async () =>
                {
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.SecondVoice);
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                }, "moving");
                // Gone before the intro could start.
                await w.Discord.MoveAsync(w.Alice, w.Home, null);
                await ExpectNoIntroAsync(w, async () =>
                {
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                    await w.Discord.MoveAsync(w.Alice, w.Home, null);
                }, "a very short visit");
            });
        }),
        ("extras: an intro does not take the bot away or interrupt a sound", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await w.SetPointsAsync(w.Bob, 1000);
                await w.Discord.MoveAsync(w.Bob, w.Home, World.SecondVoice);
                await w.ExpectThumbsUpAsync(w.Bob, $"*join <#{World.SecondVoice}>");
                await BotIsInAsync(w, World.SecondVoice);
                await ExpectNoIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "an intro in another channel");
                await BotIsInAsync(w, World.SecondVoice);

                foreach (var play in new[] { "*play hoppala", "*deep hoppala", "*play hoppala" })
                {
                    await w.Discord.MoveAsync(w.Alice, w.Home, null);
                    w.Lavalink.Lengths["hoppala"] = TimeSpan.FromMilliseconds(1500);
                    await PlaysAsync(w, w.Bob, play, "hoppala");
                    await ExpectNoIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.SecondVoice), $"an intro during {play}");
                    await Task.Delay(1000);
                    // Nothing plays now, and the intro that did not play does not count.
                    await w.Discord.MoveAsync(w.Alice, w.Home, null);
                    var intro = await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.SecondVoice), "zurna iki");
                    Check.Equal("{}", intro.Filters, $"Filters of the intro after {play}");
                    await Task.Delay(300);
                }
            });
        }),
        ("extras: two people who arrive together get one intro, and the bot does not run around", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await w.ExpectTextAsync(w.Bob, "*intro hoppala", "hoppala");
                var started = w.Lavalink.Started.Count;
                await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                await w.Discord.MoveAsync(w.Bob, w.Home, World.SecondVoice);
                await Wait.UntilAsync("an intro", () => w.Lavalink.Started.Count > started);
                await Task.Delay(1000);
                Check.Equal(started + 1, w.Lavalink.Started.Count, "Sounds after two people arrived");
                var first = Path.GetFileNameWithoutExtension(w.Lavalink.Started[started].File);
                await BotIsInAsync(w, first == "hoppala" ? World.SecondVoice : World.Voice);
                await w.ExpectThumbsUpAsync(w.Bob, "*intro off");
            });
        }),
        ("extras: an intro does not redirect the bot while it is on its way to another channel", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                w.Discord.BotJoinDelay = TimeSpan.FromMilliseconds(600);
                try
                {
                    var join = w.ExpectThumbsUpAsync(w.Bob, $"*join <#{World.SecondVoice}>");
                    await Task.Delay(50);
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                    await join;
                    await Task.Delay(1000);
                    await BotIsInAsync(w, World.SecondVoice);
                }
                finally
                {
                    w.Discord.BotJoinDelay = TimeSpan.Zero;
                }
            });
        }),
        ("extras: an intro comes once in a while, not at every reconnect", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "zurna iki");
                await Task.Delay(300);
                await w.Database.Settings.DeleteManyAsync(new BsonDocument("Key", "intro_cooldown_minutes"));
                await ExpectNoIntroAsync(w, async () =>
                {
                    await w.Discord.MoveAsync(w.Alice, w.Home, null);
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                }, "a reconnect");
                await w.ExpectThumbsUpAsync(w.Owner, "*setting set intro_cooldown_minutes 0");
                await ExpectIntroAsync(w, async () =>
                {
                    await w.Discord.MoveAsync(w.Alice, w.Home, null);
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                }, "zurna iki");
            });
        }),
        ("extras: an intro that fails does not count", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await w.ExpectThumbsUpAsync(w.Bob, $"*join <#{World.Voice}>");
                await BotIsInAsync(w, World.Voice);
                w.Lavalink.RefusesUpdates = true;
                try
                {
                    var failures = Failures();
                    await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
                    await Wait.UntilAsync("the intro to fail", () => Failures() > failures);
                }
                finally
                {
                    w.Lavalink.RefusesUpdates = false;
                }

                // Only from here on, because Alice had intros in other scenarios.
                await w.Database.Settings.DeleteManyAsync(new BsonDocument("Key", "intro_cooldown_minutes"));
                await w.Discord.MoveAsync(w.Alice, w.Home, null);
                await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "zurna iki");
            });

            int Failures() => Regex.Count(w.FullLog, "Could not play the intro");
        }),
        ("extras: no intro for muted people, or for tracks a server may not play", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                await w.Database.Mutes.InsertOneAsync(new BsonDocument { { "_id", (long)w.Alice.Id }, { "EndDateTime", DateTime.UtcNow.AddHours(1) } });
                await ExpectNoIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "the intro of somebody who is muted");
                await w.Database.Mutes.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
                await w.Discord.MoveAsync(w.Alice, w.Home, null);

                await w.AskInAsync(World.OutsideText, w.Owner, "*intros on");
                // A global track may play anywhere.
                await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Outside, World.OutsideVoice), "zurna iki");
                await Task.Delay(300);
                await w.Discord.MoveAsync(w.Alice, w.Outside, null);
                await w.ExpectTextAsync(w.Alice, "*intro hoppala", "hoppala");
                await ExpectNoIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Outside, World.OutsideVoice), "a track that is not global, in another server");
                await w.AskInAsync(World.OutsideText, w.Owner, "*intros off");
            });
        }),
        ("extras: people who are in voice when the bot starts get no intro", async w =>
        {
            await WithIntroAsync(w, async () =>
            {
                w.Home.VoiceChannelOfUser.TryRemove(FakeDiscord.Bot.Id, out _);
                w.Home.VoiceChannelOfUser[w.Alice.Id] = World.Voice;
                await ExpectNoIntroAsync(w, async () =>
                {
                    await w.StartBotAsync();
                    await w.Discord.SetMicrophoneAsync(w.Alice, w.Home, true);
                }, "a restart of the bot");
                await w.Discord.MoveAsync(w.Alice, w.Home, null);
                await ExpectIntroAsync(w, () => w.Discord.MoveAsync(w.Alice, w.Home, World.Voice), "zurna iki");
            });
        }),

        // Sound effects
        ("extras: an effect is there from the start of its sound, and gone at the next one", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.ExpectTextAsync(w.Alice, "*effects", "`*nightcore`");
            foreach (var (effect, filter) in new[]
                     {
                         ("nightcore", """{"timescale":{"rate":1.25}}"""), ("slow", """{"timescale":{"speed":0.7}}"""),
                         ("fast", """{"timescale":{"speed":1.5}}"""), ("deep", """{"timescale":{"pitch":0.7}}"""),
                         ("bass", """{"equalizer":[{"band":0,"gain":0.4},{"band":1,"gain":0.35},{"band":2,"gain":0.25},{"band":3,"gain":0.1}]}"""),
                         ("loud", """{"volume":2}""")
                     })
            {
                // A new player, which is the hardest case: join, effect and sound at once.
                await LeaveIfJoinedAsync(w);
                var (track, updates) = await PlayAndWatchAsync(w, $"*{effect} hoppala");
                Check.Equal(filter, track.Filters, $"Filters of *{effect}");
                Check.Equal(1, updates.Count, $"Requests to play *{effect}");
                Check.That(track.SinceConnected is not null, "The sound started before the voice connection was ready.");
                (track, updates) = await PlayAndWatchAsync(w, "*play hoppala");
                Check.Equal("{}", track.Filters, $"Filters of a normal sound after *{effect}");
                Check.Equal(1, updates.Count, $"Requests to play a normal sound after *{effect}");
            }

            await PlayAndWatchAsync(w, "*slow hoppala");
            Check.Equal("""{"volume":2}""", (await PlayAndWatchAsync(w, "*loud hoppala")).Track.Filters, "Filters of a second effect");
        }),
        ("extras: an effect that comes after the bot left plays nothing and does not stay", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.SetPointsAsync(w.Alice, 100);
            await LeaveIfJoinedAsync(w);
            var delay = w.Lavalink.VoiceConnectDelay;
            w.Lavalink.VoiceConnectDelay = TimeSpan.FromMilliseconds(1200);
            try
            {
                var started = w.Lavalink.Started.Count;
                var answer = w.AskAsync(w.Alice, "*nightcore hoppala");
                await Wait.UntilAsync("the bot to join", () => w.Lavalink.HasPlayer(w.Home.Id));
                await Task.Delay(200);
                await w.Discord.SayAsync(w.Alice, World.Text, "*leave");
                Check.Contains("Could not play", (await answer).Text, "Answer to an effect after leaving");
                Check.Equal(started, w.Lavalink.Started.Count, "Sounds started after leaving");
                Check.That(!w.Lavalink.HasPlayer(w.Home.Id), "Lavalink still has a player after the bot left.");
                Check.Equal(100, await w.PointsAsync(w.Alice), "Points after an effect that did not play");
            }
            finally
            {
                w.Lavalink.VoiceConnectDelay = delay;
            }

            Check.Equal("{}", (await w.PlayAsync(w.Alice, "*play hoppala")).Filters, "Filters of the next normal sound");
        }),
        ("extras: a normal sound is asked for as before when there was no effect", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await LeaveIfJoinedAsync(w);
            for (var i = 0; i < 2; i++)
            {
                var (_, updates) = await PlayAndWatchAsync(w, "*play hoppala");
                Check.Equal(1, updates.Count, "Requests to play a sound");
                Check.Equal("identifier", string.Join(",", updates[0].AsObject().Select(p => p.Key)), "Content of the request");
            }
        }),
        ("extras: effects play random tracks, cost the same and answer mistakes", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.SetPointsAsync(w.Alice, 100);
            await w.PlayAsync(w.Alice, "*slow ışık");
            await w.PlaysLoggedAsync();
            Check.Equal(90, await w.PointsAsync(w.Alice), "Points after one play with an effect");
            // After counting the points: a random track can be the same one, which has a higher price the second time.
            await WithoutMissingFileAsync(w, async () =>
            {
                Check.Equal("""{"timescale":{"rate":1.25}}""", (await w.PlayAsync(w.Alice, "*nightcore")).Filters, "Filters of a random track");
            });
            await w.PlaysLoggedAsync();
            await w.SetPointsAsync(w.Alice, 5);
            await w.ExpectTextAsync(w.Alice, "*fast hoppala", "enough points");
            var answer = await w.AskAsync(w.Alice, "*deep qqqqqqqqqq");
            Check.Contains("No track was found", answer.Text, "Answer for an unknown name");
            Check.Equal("[]", answer.Payload!["allowed_mentions"]?["parse"]?.ToJsonString() ?? "", "What the answer may ping");
        }),
        ("extras: effects work for links too", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            foreach (var (command, filters) in new[] { ("fast", """{"timescale":{"speed":1.5}}"""), ("play", "{}") })
            {
                var (track, updates) = await PlayAndWatchAsync(w, $"*{command} https://sound.test/a.mp3");
                Check.Equal("https://sound.test/a.mp3", track.File, $"Track of *{command}");
                Check.Equal(filters, track.Filters, $"Filters of *{command}");
                Check.Equal(1, updates.Count, $"Requests of *{command}");
            }
        }),
        ("extras: the web API plays with an effect, and refuses unknown ones", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            var play = $"/Audio/Play/{w.Home.Id}?audioNameOrId=hoppala";
            foreach (var (query, filters) in new[] { ("&effect=Deep", """{"timescale":{"pitch":0.7}}"""), ("", "{}"), ("&effect=", "{}") })
            {
                var started = w.Lavalink.Started.Count;
                await w.GetJsonAsync(play + query, w.Alice);
                Check.Equal(filters, w.Lavalink.Started[started].Filters, $"Filters for '{query}'");
            }

            var before = w.Lavalink.Started.Count;
            using var unknown = await w.CallApiAsync(HttpMethod.Get, play + "&effect=reverb", w.Alice);
            Check.Equal(HttpStatusCode.BadRequest, unknown.StatusCode, "An unknown effect");
            Check.Contains("Unknown effect. Use one of these: nightcore, slow", await unknown.Content.ReadAsStringAsync(), "The answer");
            Check.Equal(before, w.Lavalink.Started.Count, "Sounds started by an unknown effect");
        })
    ];

    private static async Task WithSettingAsync(World w, string key, int value, Func<Task> action)
    {
        var setting = Builders<BsonDocument>.Filter.Eq("Key", key);
        await w.Database.Settings.UpdateOneAsync(setting, Builders<BsonDocument>.Update.Set("Value", value), new UpdateOptions { IsUpsert = true });
        try
        {
            await action();
        }
        finally
        {
            await w.Database.Settings.DeleteManyAsync(setting);
        }
    }

    private static async Task StaysInAsync(World w, ulong channel, int milliseconds)
    {
        for (var watch = Stopwatch.StartNew(); watch.ElapsedMilliseconds < milliseconds; await Task.Delay(50))
        {
            Check.That(w.Home.VoiceChannelOfUser.TryGetValue(FakeDiscord.Bot.Id, out var current) && current == channel,
                $"The bot left channel {channel} after {watch.ElapsedMilliseconds} ms.");
        }
    }

    /// <summary>Alice has a short intro, intros are on, and they come fast and every time.</summary>
    private static async Task WithIntroAsync(World w, Func<Task> action)
    {
        w.Lavalink.Lengths["zurna iki"] = w.Lavalink.Lengths["hoppala"] = TimeSpan.FromMilliseconds(100);
        await w.ExpectTextAsync(w.Alice, "*intro zurna iki", "zurna iki");
        await w.ExpectThumbsUpAsync(w.Owner, "*intros on");
        await LeaveIfJoinedAsync(w);
        try
        {
            await WithSettingAsync(w, "intro_delay_ms", 100, () => WithSettingAsync(w, "intro_cooldown_minutes", 0, action));
        }
        finally
        {
            w.Lavalink.Lengths.Clear();
            await w.ExpectThumbsUpAsync(w.Owner, "*intros off");
            await w.ExpectThumbsUpAsync(w.Alice, "*intro off");
        }
    }

    private static async Task<StartedTrack> ExpectIntroAsync(World w, Func<Task> action, string expected)
    {
        var started = w.Lavalink.Started.Count;
        await action();
        await Wait.UntilAsync("the intro to start", () => w.Lavalink.Started.Count > started);
        var track = w.Lavalink.Started[started];
        Check.Equal(expected, Path.GetFileNameWithoutExtension(track.File), "Intro");
        return track;
    }

    private static Task ExpectNoIntroAsync(World w, Func<Task> action, string what) => w.ExpectSilenceAsync(async () =>
    {
        await action();
        await Task.Delay(400);
    }, what);

    /// <summary>Plays and returns what the bot asked Lavalink for, without the requests that only connect it to voice.</summary>
    private static async Task<(StartedTrack Track, List<JsonNode> Updates)> PlayAndWatchAsync(World w, string command)
    {
        var mark = w.Lavalink.PlayerUpdates.Count;
        var track = await w.PlayAsync(w.Alice, command);
        await w.PlaysLoggedAsync();
        return (track, w.Lavalink.PlayerUpdates.Skip(mark).Where(u => u["voice"] is null).ToList());
    }
}
