using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MedicBot.Harness;

/// <summary>What the web UI needs from the bot: uploads, editing, share links and lists.</summary>
public static class WebScenarios
{
    private const string WebUi = "https://medicbot.comaristan.com";

    public static readonly (string Name, Func<World, Task> Run)[] All =
    [
        ("web: the profile shows the person's servers and whether they may add sounds", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Outside, World.OutsideVoice);
            await w.SettleAsync();
            var alice = await w.GetJsonAsync("/User/@me", w.Alice);
            Check.Equal(w.Alice.Id.ToString(), (string?)alice["id"], "ID, as text");
            Check.Equal("alice", (string?)alice["name"], "Name");
            Check.That(((string?)alice["avatarUrl"])?.StartsWith("https://") == true, $"The avatar has no address: {alice["avatarUrl"]}");
            Check.Equal(true, (bool)alice["canAdd"]!, "Alice may add");
            Check.Equal("Home False, Outside True", string.Join(", ", alice["guilds"]!.AsArray().Select(g => $"{g!["name"]} {g["isInVoice"]}".Replace("true", "True").Replace("false", "False"))),
                "Servers of Alice, and whether she is in voice there");
            Check.Equal(w.Home.Id.ToString(), (string?)alice["guilds"]![0]!["id"], "Server ID, as text");
            Check.Equal("Home", string.Join(", ", (await w.GetJsonAsync("/User/@me", w.Bob))["guilds"]!.AsArray().Select(g => g!["name"])), "Servers of Bob");
            await AsTesterAsync(w, w.Alice, async () =>
                Check.Equal(false, (bool)(await w.GetJsonAsync("/User/@me", w.Alice))["canAdd"]!, "A global tester may add"));
        }),

        // Uploads
        ("web: an upload becomes a track, named like in Discord", async w =>
        {
            await using var hub = await HubListener.ConnectAsync(w);
            (HttpStatusCode Status, string Text) answer = default;
            await hub.ExpectOneChangeAsync("an upload", async () =>
                answer = await UploadAsync(w, w.Alice, SoundSamples.Mp3, " .Yüklenen ISLIK. ", ["İLK", "ilk", " "], ["KOMİK", "Islık"]));
            Check.Equal(HttpStatusCode.Created, answer.Status, $"Upload ({answer.Text})");
            var track = JsonNode.Parse(answer.Text)!;
            Check.Equal("yüklenen ıslık", (string?)track["name"], "Name");
            Check.Equal("ilk", string.Join(",", track["aliases"]!.AsArray()), "Aliases");
            Check.Equal("komik,ıslık", string.Join(",", track["tags"]!.AsArray()), "Tags");
            Check.That((bool)track["canEdit"]! && (bool)track["canDelete"]! && !(bool)track["isFavorite"]!, $"Wrong rights: {answer.Text}");
            Check.That(File.ReadAllBytes(w.InBotFolder("res/yüklenen ıslık.mp3")).SequenceEqual(SoundSamples.Mp3), "The stored file differs from the upload.");
            var stored = (await w.TrackAsync("yüklenen ıslık"))!;
            Check.Equal((long)w.Alice.Id, stored["OwnerId"].ToInt64(), "Owner");
            Check.Equal(false, stored["IsGlobal"].AsBoolean, "Global");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete Yüklenen ISLIK");
        }),
        ("web: large formats are made smaller, others stay as they are", async w =>
        {
            foreach (var (sound, file) in new[]
                     {
                         (Samples.Wav(), "biçim.m4a"), (SoundSamples.Flac, "biçim.m4a"), (SoundSamples.WebM, "biçim.webm"), (SoundSamples.Mp3, "biçim.mp3")
                     })
            {
                var (status, text) = await UploadAsync(w, w.Alice, sound, "biçim", fileName: "wrong.txt");
                Check.Equal(HttpStatusCode.Created, status, $"Upload for {file} ({text})");
                var stored = Encoding.Latin1.GetString(File.ReadAllBytes(w.InBotFolder($"res/{file}")));
                if (file.EndsWith(".m4a"))
                {
                    Check.That(stored.IndexOf("moov", StringComparison.Ordinal) is var start and > 0 && start < stored.IndexOf("mdat", StringComparison.Ordinal),
                        "A phone must load the whole m4a before it can play it.");
                }

                await DeleteTrackAsync(w, text);
            }

            ExpectEmptyTemp(w);
        }),
        ("web: a bad upload gets an answer that says what is wrong, and leaves nothing behind", async w =>
        {
            var files = Directory.GetFiles(w.InBotFolder("res")).Length;
            var playlist = Encoding.UTF8.GetBytes($"#EXTM3U\n#EXT-X-TARGETDURATION:1\n#EXTINF:1,\n{w.InBotFolder("res/hoppala.wav").Replace('\\', '/')}\n#EXT-X-ENDLIST\n");
            foreach (var (what, sound, name, aliases, tags, expected, part) in new (string, byte[]?, string?, string[], string[], HttpStatusCode, string)[]
                     {
                         ("no file", null, "iyi ad", [], [], HttpStatusCode.BadRequest, "no file"),
                         ("no name", SoundSamples.Mp3, null, [], [], HttpStatusCode.BadRequest, "empty"),
                         ("only dots as the name", SoundSamples.Mp3, " .. ", [], [], HttpStatusCode.BadRequest, "empty"),
                         ("a path as the name", SoundSamples.Mp3, "../img/x", [], [], HttpStatusCode.BadRequest, "invalid characters"),
                         ("a long name", SoundSamples.Mp3, new string('a', 101), [], [], HttpStatusCode.BadRequest, "too long"),
                         ("a very long name", SoundSamples.Mp3, new string('a', 100_000), [], [], HttpStatusCode.BadRequest, "too long"),
                         ("a tag with a colon", SoundSamples.Mp3, "iyi ad", [], ["a:b"], HttpStatusCode.BadRequest, "tag"),
                         ("a text", "This is only a text, and not a sound at all."u8.ToArray(), "iyi ad", [], [], HttpStatusCode.UnsupportedMediaType, "not a sound"),
                         ("an empty file", [], "iyi ad", [], [], HttpStatusCode.UnsupportedMediaType, "not a sound"),
                         ("a picture", Samples.Png(40), "iyi ad", [], [], HttpStatusCode.UnsupportedMediaType, "not a sound"),
                         ("noise", Samples.Opaque("x", 50_000), "iyi ad", [], [], HttpStatusCode.UnsupportedMediaType, "not a sound"),
                         ("a playlist that names a file of the bot", playlist, "iyi ad", [], [], HttpStatusCode.UnsupportedMediaType, "not a sound"),
                         ("eleven minutes", SoundSamples.LongWav(TimeSpan.FromMinutes(11), 8000), "iyi ad", [], [], HttpStatusCode.BadRequest, "10 minutes"),
                         ("a name that exists", SoundSamples.Mp3, "HOPPALA", [], [], HttpStatusCode.Conflict, "hoppala already exists"),
                         ("an alias that is a name", SoundSamples.Mp3, "iyi ad", ["Işık"], [], HttpStatusCode.Conflict, "ışık already exists")
                     })
            {
                var (status, text) = await UploadAsync(w, w.Alice, sound, name, aliases, tags);
                Check.Equal(expected, status, $"Upload with {what} ({text})");
                Check.Contains(part, text, $"Answer to an upload with {what}");
            }

            var (strangerStatus, strangerText) = await UploadAsync(w, w.NewUser("stranger"), SoundSamples.Mp3, "iyi ad");
            Check.Equal(HttpStatusCode.Forbidden, strangerStatus, $"Upload by a stranger ({strangerText})");
            await AsTesterAsync(w, w.Alice, async () =>
                Check.Equal(HttpStatusCode.Forbidden, (await UploadAsync(w, w.Alice, SoundSamples.Mp3, "iyi ad")).Status, "Upload by a global tester"));
            Check.Equal(HttpStatusCode.Unauthorized, (await UploadAsync(w, null, SoundSamples.Mp3, "iyi ad")).Status, "Upload without a login");
            Check.That(await w.TrackAsync("iyi ad") is null, "A refused upload was added.");
            Check.Equal(files, Directory.GetFiles(w.InBotFolder("res")).Length, "Files in res");
            ExpectEmptyTemp(w);
        }),
        ("web: a name that only differs in capital letters is the same name", async w =>
        {
            // From an old archive or the import. Commands can't create these.
            await w.InsertTrackAsync("Eski Şarkı IĞDIR", [], [], false);
            await w.InsertTrackAsync("Inci", [], [], false);
            foreach (var name in new[] { "eski şarkı ığdır", "ESKİ ŞARKI IĞDIR", "inci" })
            {
                Check.Equal(HttpStatusCode.Conflict, (await UploadAsync(w, w.Alice, SoundSamples.Mp3, name)).Status, $"Upload as '{name}'");
                await w.ExpectTextAsync(w.Alice, $"*add {name}", "already exists", new FakeAttachment("a.mp3", SoundSamples.Mp3));
            }

            await w.Database.Tracks.DeleteManyAsync(Builders<BsonDocument>.Filter.In("Name", new[] { "Eski Şarkı IĞDIR", "Inci" }));
        }),
        ("web: two uploads with the same name at once add one track", async w =>
        {
            var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => UploadAsync(w, w.Alice, SoundSamples.Mp3, "çift tık")));
            Check.Equal(1, answers.Count(a => a.Status == HttpStatusCode.Created), "Uploads that worked");
            Check.Equal(4, answers.Count(a => a.Status == HttpStatusCode.Conflict), "Uploads that were refused");
            Check.Equal(1, Directory.GetFiles(w.InBotFolder("res"), "çift tık*").Length, "Files");
            await DeleteTrackAsync(w, answers.Single(a => a.Status == HttpStatusCode.Created).Text);
        }),
        ("web: uploads up to 50 MB work, and larger ones are refused with a text", async w =>
        {
            // More than the 30 MB that ASP.NET allows by default.
            var (status, text) = await UploadAsync(w, w.Alice, SoundSamples.LongWav(TimeSpan.FromMinutes(7)), "uzun ses");
            Check.Equal(HttpStatusCode.Created, status, $"Upload of 40 MB ({text})");
            await DeleteTrackAsync(w, text);
            foreach (var sayLength in new[] { true, false })
            {
                (status, text) = await UploadAsync(w, w.Alice, new byte[50 * 1024 * 1024 + 1], "uzun ses", sayLength: sayLength);
                Check.Equal(HttpStatusCode.RequestEntityTooLarge, status, "Upload of more than 50 MB");
                Check.Equal("The file is too large. The limit is 50 MB.", text, "Answer");
            }

            ExpectEmptyTemp(w);
        }),
        ("web: the limit also counts parts of an upload that nobody asked for", async w =>
        {
            foreach (var sayLength in new[] { true, false })
            {
                var form = new MultipartFormDataContent { { new ByteArrayContent(new byte[260 * 1024 * 1024]), "junk" } };
                try
                {
                    using var response = await w.CallApiAsync(HttpMethod.Post, "/Audio", w.Alice, r =>
                    {
                        r.Content = form;
                        r.Headers.TransferEncodingChunked = sayLength ? null : true;
                        // So that the answer can come before the content is sent.
                        r.Headers.ExpectContinue = sayLength;
                    });
                    Check.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode, "Upload of 260 MB of something else");
                    Check.Equal("The file is too large. The limit is 50 MB.", await response.Content.ReadAsStringAsync(), "Answer");
                }
                catch (HttpRequestException) when (!sayLength)
                {
                    // Also fine: the bot closes the connection while the rest is still being sent.
                }
            }
        }),
        ("web: uploads work without FFmpeg", async w =>
        {
            w.BotSettings["MedicBot_Uploads__FfmpegPath"] = w.BotSettings["MedicBot_Uploads__FfprobePath"] = "no-such-program";
            await RestartAsync(w);
            try
            {
                foreach (var (sound, extension) in new[] { (Samples.Wav(), ".wav"), (SoundSamples.Mp3, ".mp3"), (SoundSamples.Flac, ".flac"), (SoundSamples.WebM, ".webm"),
                             (Samples.Opaque("\0\0\0\u0018ftypM4A ", 1000), ".m4a") })
                {
                    var (status, text) = await UploadAsync(w, w.Alice, sound, "yalın");
                    Check.Equal(HttpStatusCode.Created, status, $"Upload of {extension} ({text})");
                    Check.That(File.ReadAllBytes(w.InBotFolder("res/yalın" + extension)).SequenceEqual(sound), $"The {extension} file was changed.");
                    await DeleteTrackAsync(w, text);
                }

                foreach (var other in new[] { Samples.Png(40), Photo("heic"), Photo("avif"), Photo("mif1"), Samples.Opaque("RIFF0000WEBP", 1000), "#!/bin/sh and more text"u8.ToArray(), [1, 2] })
                {
                    Check.Equal(HttpStatusCode.UnsupportedMediaType, (await UploadAsync(w, w.Alice, other, "yalın")).Status, "Something that is not a sound");
                }
            }
            finally
            {
                w.BotSettings.Clear();
                await RestartAsync(w);
            }
        }),

        // Changing and deleting
        ("web: details can be changed by the person who added the track and the bot owner", async w =>
        {
            await using var hub = await HubListener.ConnectAsync(w);
            var id = (await w.TrackAsync("zurna iki"))!["_id"].ToString()!;
            foreach (var (user, expected) in new[] { (w.Bob, HttpStatusCode.Forbidden), (w.BotOwner, HttpStatusCode.OK), (w.Alice, HttpStatusCode.OK) })
            {
                Check.Equal(expected, (await ChangeAsync(w, user, id, "zurna iki", [], [])).Status, $"Change by {user.Name}");
            }

            // Nobody in the list may see this one and not own it, so the answer does not say that it exists.
            var hidden = (await w.TrackAsync("hoppala"))!["_id"].ToString()!;
            foreach (var (user, track) in new[] { (w.BotOwner, hidden), (w.Alice, ObjectId.GenerateNewId().ToString()), (w.Alice, "nonsense") })
            {
                Check.Equal(HttpStatusCode.NotFound, (await ChangeAsync(w, user, track, "x", [], [])).Status, $"Change of {track} by {user.Name}");
            }

            foreach (var (name, aliases, expected) in new (string, string[], HttpStatusCode)[]
                     {
                         ("", [], HttpStatusCode.BadRequest), ("a/b", [], HttpStatusCode.BadRequest), ("Hoppala", [], HttpStatusCode.Conflict),
                         ("zurna iki", ["hoppala"], HttpStatusCode.Conflict)
                     })
            {
                Check.Equal(expected, (await ChangeAsync(w, w.Alice, id, name, aliases, [])).Status, $"Change to '{name}' with aliases '{string.Join(",", aliases)}'");
            }

            (HttpStatusCode Status, string Text) answer = default;
            await hub.ExpectOneChangeAsync("changed details", async () => answer = await ChangeAsync(w, w.Alice, id, "Davul İKİ", ["Zurna", "çift"], ["Düğün"]));
            Check.Equal(HttpStatusCode.OK, answer.Status, answer.Text);
            var stored = (await w.TrackAsync("davul iki"))!;
            Check.Equal("zurna,çift | düğün", $"{string.Join(",", stored["Aliases"].AsBsonArray)} | {string.Join(",", stored["Tags"].AsBsonArray)}", "Aliases and tags");
            Check.Equal("davul iki", (string?)JsonNode.Parse(answer.Text)!["name"], "Name in the answer");
            Check.Equal("res/zurna iki.wav", stored["Path"].AsString, "Path");
            await ChangeAsync(w, w.Alice, id, "zurna iki", [], []);
            Check.Equal(0, (await w.TrackAsync("zurna iki"))!["Aliases"].AsBsonArray.Count, "Aliases after removing all");
        }),
        ("web: an older track keeps what would not be allowed any more, until somebody changes it", async w =>
        {
            await w.InsertTrackAsync("Ne?", ["Kim: ben"], ["a:b"], false);
            var id = (await w.TrackAsync("Ne?"))!["_id"].ToString()!;
            foreach (var (name, aliases, tags) in new (string, string[], string[])[]
                     {
                         ("Ne??", ["Kim: ben"], ["a:b"]), ("Ne?", ["kim: sen"], ["a:b"]), ("Ne?", ["Kim: ben"], ["a:b", "c:d"])
                     })
            {
                Check.Equal(HttpStatusCode.BadRequest, (await ChangeAsync(w, w.Alice, id, name, aliases, tags)).Status, "A new text that is not allowed");
            }

            var (status, text) = await ChangeAsync(w, w.Alice, id, "Ne?", ["Kim: ben"], ["a:b", "YENİ"]);
            Check.Equal(HttpStatusCode.OK, status, $"A new tag ({text})");
            var track = (await w.TrackAsync("Ne?"))!;
            Check.Equal("Kim: ben | a:b,yeni", $"{string.Join(",", track["Aliases"].AsBsonArray)} | {string.Join(",", track["Tags"].AsBsonArray)}", "Aliases and tags");
            await w.Database.Tracks.DeleteOneAsync(new BsonDocument("Name", "Ne?"));
        }),
        ("web: *tag confirms what it stored", async w =>
        {
            foreach (var (typed, expected) in new[] { ("...", "The tag is invalid, because it is empty."), ("V1.", "Added tag v1 to ışık") })
            {
                await w.ExpectTextAsync(w.Alice, "*tag ışık", "Which tag");
                await Task.Delay(200);
                var mark = w.Discord.Mark();
                await w.Discord.SayAsync(w.Alice, World.Text, typed);
                await Wait.UntilAsync("an answer to the tag", () => w.Discord.ActionsSince(mark).Count > 0);
                Check.Equal(expected, w.Discord.ActionsSince(mark)[0].Text, $"Answer to the tag '{typed}'");
            }

            Check.Equal("müzik,v1", string.Join(",", (await w.TrackAsync("ışık"))!["Tags"].AsBsonArray), "Tags");
            await w.Database.Tracks.UpdateOneAsync(new BsonDocument("Name", "ışık"), Builders<BsonDocument>.Update.Pull("Tags", "v1"));
        }),
        ("web: two changes right after each other are both seen", async w =>
        {
            var id = (await w.TrackAsync("hoppala"))!["_id"].ToString()!;
            for (var i = 0; i < 4; i++)
            {
                await ChangeAsync(w, w.Alice, id, "hoppala", [], [$"önce {i}"]);
                using var first = await w.CallApiAsync(HttpMethod.Get, "/Audio", w.Alice);
                await ChangeAsync(w, w.Alice, id, "hoppala", [], [$"sonra {i}"]);
                using var second = await w.CallApiAsync(HttpMethod.Get, "/Audio", w.Alice, r => r.Headers.IfModifiedSince = first.Content.Headers.LastModified);
                Check.Equal(HttpStatusCode.OK, second.StatusCode, "The list after the second change");
                Check.Contains($"sonra {i}", await second.Content.ReadAsStringAsync(), "The list after the second change");
            }

            await ChangeAsync(w, w.Alice, id, "hoppala", [], []);
        }),
        ("web: a play does not undo a change that was made meanwhile", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await w.PlayAsync(w.Alice, "*play hoppala");
            await w.PlaysLoggedAsync();
            var id = (await w.TrackAsync("hoppala"))!["_id"].ToString()!;
            Check.Equal(HttpStatusCode.OK, (await ChangeAsync(w, w.Alice, id, "hoppala", ["yeni takma ad"], ["yeni etiket"])).Status, "Change");
            // "!!" plays the track as the bot remembers it, from before the change.
            await w.PlayAsync(w.Alice, "*play !!");
            await w.PlaysLoggedAsync();
            var track = (await w.TrackAsync("hoppala"))!;
            Check.Equal("yeni takma ad", string.Join(",", track["Aliases"].AsBsonArray), "Aliases after the play");
            Check.Equal(2, track["Price"].ToInt32(), "Price after two plays");
            await ChangeAsync(w, w.Alice, id, "hoppala", [], []);
        }),
        ("web: deleting follows the rules of *delete, and the list is loaded again", async w =>
        {
            await using var hub = await HubListener.ConnectAsync(w);
            var id = IdOf((await UploadAsync(w, w.Alice, SoundSamples.Mp3, "silinecek")).Text);
            await w.Database.Tracks.UpdateOneAsync(new BsonDocument("Name", "silinecek"), Builders<BsonDocument>.Update.Set("IsGlobal", true));
            // The newest change is another track, so the time of the newest change stays the same.
            await ChangeAsync(w, w.Alice, (await w.TrackAsync("hoppala"))!["_id"].ToString()!, "hoppala", [], []);
            // Right after a change, the list is always sent.
            await Task.Delay(3100);
            using var list = await w.CallApiAsync(HttpMethod.Get, "/Audio", w.Alice);
            foreach (var user in new[] { w.Bob, w.BotOwner })
            {
                using var refused = await w.CallApiAsync(HttpMethod.Delete, $"/Audio/{id}", user);
                Check.Equal(HttpStatusCode.Forbidden, refused.StatusCode, $"Delete by {user.Name}");
            }

            using var cached = await w.CallApiAsync(HttpMethod.Get, "/Audio", w.Alice, r => r.Headers.IfModifiedSince = list.Content.Headers.LastModified);
            Check.Equal(HttpStatusCode.NotModified, cached.StatusCode, "The list before the delete");
            await hub.ExpectOneChangeAsync("a delete", async () =>
            {
                using var deleted = await w.CallApiAsync(HttpMethod.Delete, $"/Audio/{id}", w.Alice);
                Check.Equal(HttpStatusCode.NoContent, deleted.StatusCode, "Delete");
            });
            Check.That(!File.Exists(w.InBotFolder("res/silinecek.mp3")), "The file is still there.");
            using var changed = await w.CallApiAsync(HttpMethod.Get, "/Audio", w.Alice, r => r.Headers.IfModifiedSince = list.Content.Headers.LastModified);
            Check.Equal(HttpStatusCode.OK, changed.StatusCode, "The list after the delete");
            using var again = await w.CallApiAsync(HttpMethod.Delete, $"/Audio/{id}", w.Alice);
            Check.Equal(HttpStatusCode.NotFound, again.StatusCode, "Second delete");
        }),
        ("web: open pages hear once about each change made in Discord, and not about plays", async w =>
        {
            await using var hub = await HubListener.ConnectAsync(w);
            await hub.ExpectOneChangeAsync("*add", () => w.ExpectThumbsUpAsync(w.Alice, "*add haber", new FakeAttachment("a.mp3", SoundSamples.Mp3)));
            await hub.ExpectOneChangeAsync("a tag", async () =>
            {
                await w.ExpectTextAsync(w.Alice, "*tag ışık", "Which tag");
                await Task.Delay(200);
                var mark = w.Discord.Mark();
                await w.Discord.SayAsync(w.Alice, World.Text, "ISLAK");
                await Wait.UntilAsync("the tag to be confirmed", () => w.Discord.ActionsSince(mark).Any(a => a.Text.Contains("Added tag ıslak to")));
            });
            Check.That((await w.TrackAsync("ışık"))!["Tags"].AsBsonArray.Contains("ıslak"), "The tag was not stored with Turkish small letters.");
            await hub.ExpectOneChangeAsync("*delete", () => w.ExpectThumbsUpAsync(w.Alice, "*delete haber"));
            await hub.ExpectOneChangeAsync("an archive with two sounds",
                () => w.ExpectTextAsync(w.Alice, "*add arsiv", "Added 2 sounds.", new FakeAttachment("pack.7z", Samples.SevenZip)));
            await w.ExpectThumbsUpAsync(w.Alice, "*delete seven one");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete seven two");
            await hub.ExpectOneChangeAsync("*import", async () =>
            {
                var mark = w.Discord.Mark();
                await w.Discord.SayAsync(w.Owner, World.Text, "*import", new FakeAttachment("old.json", Encoding.UTF8.GetBytes(
                    """{"a":{"Name":"içe bir","FileName":"a.mp3","OwnerId":1,"Aliases":[],"Collections":[]},"b":{"Name":"içe iki","FileName":"b.mp3","OwnerId":1,"Aliases":[],"Collections":[]}}""")));
                await Wait.UntilAsync("the import", () => w.Discord.ActionsSince(mark).Any(a => a.Text.Contains("Import done")));
            });
            await w.Database.Tracks.DeleteManyAsync(new BsonDocument("Name", new BsonRegularExpression("^içe ")));
            await w.Database.Tracks.UpdateOneAsync(new BsonDocument("Name", "ışık"), Builders<BsonDocument>.Update.Pull("Tags", "ıslak"));

            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            var (changes, plays) = (hub.Count("ReceiveTracksChanged"), hub.Count("ReceiveRecentPlay"));
            await w.PlayAsync(w.Alice, "*play hoppala");
            await Wait.UntilAsync("open pages to hear about the play", () => hub.Count("ReceiveRecentPlay") > plays);
            await Task.Delay(200);
            Check.Equal(changes, hub.Count("ReceiveTracksChanged"), "Changes that open pages heard about after a play");
        }),

        // Share links
        ("web: sharing gives the same link each time, and the list shows it until it is removed", async w =>
        {
            var id = (await w.TrackAsync("hoppala"))!["_id"].ToString()!;
            var shares = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ShareAsync(w, w.Alice, id)));
            Check.Equal(1, shares.Distinct().Count(), "Different links for the same person and track");
            var code = shares[0];
            Check.That(code.Length == 8 && !code.Intersect("0Oo1lI").Any() && code.All(char.IsAsciiLetterOrDigit), $"Not a good code: {code}");
            var bobs = await ShareAsync(w, w.Bob, id);
            Check.That(bobs != code, "Two people got the same link.");
            var second = await ShareAsync(w, w.Alice, (await w.TrackAsync("şarkı"))!["_id"].ToString()!);
            var list = (await w.GetJsonAsync("/User/@me/Shares", w.Alice)).AsArray();
            Check.Equal($"{second} şarkı, {code} hoppala", string.Join(", ", list.Select(s => $"{s!["code"]} {s["trackName"]}")), "Shares of Alice");
            Check.Equal(id, (string?)list[1]!["trackId"], "Track ID");
            Check.Equal($"{WebUi}/s/{code}", (string?)list[1]!["url"], "Address");
            Check.That(DateTimeOffset.UtcNow - DateTimeOffset.Parse((string)list[1]!["createdAt"]!) < TimeSpan.FromMinutes(1), "Wrong date.");

            foreach (var (user, share, expected) in new[]
                     {
                         (w.Bob, code, HttpStatusCode.NotFound), (w.Alice, "nonsense", HttpStatusCode.NotFound), (w.Alice, code, HttpStatusCode.NoContent),
                         (w.Alice, code, HttpStatusCode.NotFound), (w.BotOwner, second, HttpStatusCode.NoContent), (w.Bob, bobs, HttpStatusCode.NoContent)
                     })
            {
                using var response = await w.CallApiAsync(HttpMethod.Delete, $"/Share/{share}", user);
                Check.Equal(expected, response.StatusCode, $"Removing {share} as {user.Name}");
            }

            Check.Equal(HttpStatusCode.NotFound, (await OpenAsync(w, $"/s/{code}")).Status, "A removed link");
            Check.That(await ShareAsync(w, w.Alice, id) != code, "A removed link came back.");
            await w.Database.Shares.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        }),
        ("web: only the owner of the bot decides which sounds are for every server", async w =>
        {
            var id = (await w.TrackAsync("zurna iki"))!["_id"].ToString()!;
            async Task<bool> IsGlobalAsync() => (await w.TrackAsync("zurna iki"))!["IsGlobal"].AsBoolean;
            var before = await IsGlobalAsync();
            try
            {
                Check.Equal(before, (bool)(await w.GetJsonAsync("/Audio?enriched=true", w.Alice)).AsArray().First(t => (string)t!["id"]! == id)!["isGlobal"]!, "The mark in the list");
                Check.Equal(HttpStatusCode.Forbidden, (await ChangeAsync(w, w.Alice, id, "zurna iki", [], [], !before)).Status, "A change of the mark by the person who added it");
                Check.Equal(before, await IsGlobalAsync(), "The mark after that");
                Check.Equal(HttpStatusCode.OK, (await ChangeAsync(w, w.Alice, id, "zurna iki", [], [], before)).Status, "The same mark again");
                Check.Equal(HttpStatusCode.OK, (await ChangeAsync(w, w.BotOwner, id, "zurna iki", [], [], false)).Status, "A change by the owner");
                Check.Equal(false, await IsGlobalAsync(), "The mark after the owner changed it");
                Check.Equal(false, (await w.GetJsonAsync("/User/@me", w.Alice))["isOwner"]!.GetValue<bool>(), "isOwner of Alice");
                Check.Equal(true, (await w.GetJsonAsync("/User/@me", w.BotOwner))["isOwner"]!.GetValue<bool>(), "isOwner of the owner");
            }
            finally
            {
                await w.Database.Tracks.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("Name", "zurna iki"), Builders<BsonDocument>.Update.Set("IsGlobal", before));
            }
        }),
        ("web: a share link opens a page that is safe and says nothing about people", async w =>
        {
            const string name = "<script>alert(1)</script> \"ş\" & 'x'";
            await w.InsertTrackAsync(name, [], [], false);
            await w.Database.Tracks.UpdateOneAsync(new BsonDocument("Name", name), Builders<BsonDocument>.Update.Set("Path", "res/hoppala.wav"));
            var code = await ShareAsync(w, w.Alice, (await w.TrackAsync(name))!["_id"].ToString()!);
            foreach (var (path, audio) in new[] { ($"/s/{code}", $"{code}/audio"), ($"/s/{code}/", "audio") })
            {
                var page = await OpenAsync(w, path);
                Check.Equal(HttpStatusCode.OK, page.Status, $"GET {path}");
                Check.Contains("text/html", page.Response.Content.Headers.ContentType!.ToString(), "Type");
                Check.Contains($"src=\"{audio}\"", page.Text, "Player");
                Check.Contains($"href=\"{audio}?download=true\"", page.Text, "Download link");
                Check.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &quot;ş&quot; &amp; &#x27;x&#x27;", page.Text, "Name");
                Check.That(!page.Text.Contains("<script>alert"), "The name of a track can run as a script.");
                Check.Contains($"<meta property=\"og:url\" content=\"{WebUi}/s/{code}\">", page.Text, "Preview");
                Check.That(!page.Text.Contains(w.Alice.Name, StringComparison.OrdinalIgnoreCase) && !page.Text.Contains(w.Alice.Id.ToString()), "The page names the person.");
                Check.Contains("noindex", page.Response.Headers.GetValues("X-Robots-Tag").Single(), "Search engines");
                Check.That(!page.Response.Headers.Contains("Set-Cookie"), "The page sets a cookie.");
                var policy = page.Response.Headers.GetValues("Content-Security-Policy").Single();
                var nonce = System.Text.RegularExpressions.Regex.Match(policy, "script-src 'nonce-([0-9A-F]{32})'").Groups[1].Value;
                Check.That(nonce != "" && policy.StartsWith("default-src 'none'") && !policy.Contains("unsafe") && !policy.Contains('*'), $"A weak policy: {policy}");
                Check.Contains($"<script nonce=\"{nonce}\">", page.Text, "Script");
                Check.That((await OpenAsync(w, path)).Response.Headers.GetValues("Content-Security-Policy").Single() != policy, "The nonce is always the same.");
            }

            using var head = await w.CallApiAsync(HttpMethod.Head, $"/s/{code}", null);
            Check.Equal(HttpStatusCode.OK, head.StatusCode, "HEAD");
            await w.Database.Tracks.DeleteOneAsync(new BsonDocument("Name", name));
            foreach (var path in new[] { $"/s/{code}", "/s/unknown1", "/s/%3Cb%3E" })
            {
                var gone = await OpenAsync(w, path);
                Check.Equal(HttpStatusCode.NotFound, gone.Status, $"GET {path}");
                Check.Contains("This link does not work any more", gone.Text, $"Page for {path}");
                Check.Equal(HttpStatusCode.NotFound, (await OpenAsync(w, path + "/audio")).Status, $"GET {path}/audio");
            }

            await w.Database.Shares.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        }),
        ("web: without the database, share links say that something went wrong", async w =>
        {
            var code = await ShareAsync(w, w.Alice, (await w.TrackAsync("ışık"))!["_id"].ToString()!);
            // A view that fails when it is read.
            await w.Database.Db.RenameCollectionAsync("shares", "sharesAway");
            try
            {
                await w.Database.Db.RunCommandAsync<BsonDocument>(BsonDocument.Parse(
                    """{ create: "shares", viewOn: "audioTracks", pipeline: [{ $project: { _id: { $toInt: "$Name" }, UserId: { $toInt: "$Name" } } }] }"""));
                var page = await OpenAsync(w, $"/s/{code}");
                Check.Equal(HttpStatusCode.InternalServerError, page.Status, "Page");
                Check.Contains("text/html", page.Response.Content.Headers.ContentType?.ToString() ?? "", "Type of the page");
                Check.Contains("<h1>Something went wrong</h1>", page.Text, "Page");
                foreach (var (method, path, user) in new[]
                         {
                             (HttpMethod.Get, $"/s/{code}/audio", null), (HttpMethod.Delete, $"/Share/{code}", w.Alice), (HttpMethod.Get, "/User/@me/Shares", w.Alice)
                         })
                {
                    using var response = await w.CallApiAsync(method, path, user);
                    Check.Equal(HttpStatusCode.InternalServerError, response.StatusCode, $"{method} {path}");
                    Check.Equal("Something went wrong. Please try again later.", await response.Content.ReadAsStringAsync(), $"{method} {path}");
                }
            }
            finally
            {
                await w.Database.Db.DropCollectionAsync("shares");
                await w.Database.Db.RenameCollectionAsync("sharesAway", "shares");
            }

            Check.Equal(HttpStatusCode.OK, (await OpenAsync(w, $"/s/{code}")).Status, "The page afterwards");
            await w.Database.Shares.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        }),
        ("web: a shared sound can be played, searched and downloaded without a login", async w =>
        {
            var code = await ShareAsync(w, w.Alice, (await w.TrackAsync("ışık"))!["_id"].ToString()!);
            await ExpectSoundAsync(w, $"/s/{code}/audio", null, "ışık.wav");
            // Deleting the track ends the link.
            var id = IdOf((await UploadAsync(w, w.Alice, SoundSamples.Mp3, "kısa ömür")).Text);
            var second = await ShareAsync(w, w.Alice, id);
            await w.ExpectThumbsUpAsync(w.Alice, "*delete kısa ömür");
            Check.Equal(HttpStatusCode.NotFound, (await OpenAsync(w, $"/s/{second}")).Status, "The link of a deleted track");
            Check.Equal(0L, await w.Database.Shares.CountDocumentsAsync(new BsonDocument("_id", second)), "Shares left over");
            await w.Database.Shares.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        }),
        ("web: a file that is a web page is never opened as one", async w =>
        {
            File.WriteAllText(w.InBotFolder("res/evil.html"), "<script>alert(1)</script>");
            await w.InsertTrackAsync("kötü", [], [], false);
            await w.Database.Tracks.UpdateOneAsync(new BsonDocument("Name", "kötü"), Builders<BsonDocument>.Update.Set("Path", "res/evil.html"));
            var id = (await w.TrackAsync("kötü"))!["_id"].ToString()!;
            var code = await ShareAsync(w, w.Alice, id);
            foreach (var (path, user) in new[] { ($"/s/{code}/audio", null), ($"/Audio/{id}", w.Alice) })
            {
                using var response = await w.CallApiAsync(HttpMethod.Get, path, user);
                Check.Equal("application/octet-stream", response.Content.Headers.ContentType!.ToString(), $"Type of {path}");
                Check.Equal("nosniff", string.Join(",", response.Headers.GetValues("X-Content-Type-Options")), $"Guessing the type of {path}");
            }

            using var deleted = await w.CallApiAsync(HttpMethod.Delete, $"/Audio/{id}", w.Alice);
            await w.Database.Shares.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        }),

        // Who may do what
        ("web: a sound can be searched and downloaded with its name", async w =>
        {
            var id = (await w.TrackAsync("ışık"))!["_id"];
            await ExpectSoundAsync(w, $"/Audio/{id}", w.Alice, "ışık.wav");
            using var nonsense = await w.CallApiAsync(HttpMethod.Get, "/Audio/nonsense", w.Alice);
            Check.Equal(HttpStatusCode.NotFound, nonsense.StatusCode, "An ID that is none");
            using var missing = await w.CallApiAsync(HttpMethod.Get, $"/Audio/{(await w.TrackAsync("dosyasız"))!["_id"]}", w.Alice);
            Check.Equal(HttpStatusCode.NotFound, missing.StatusCode, "A track without a file");
        }),
        ("web: who may not see a track can't play, download or share it by its ID", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            var (secret, global) = ((await w.TrackAsync("hoppala"))!["_id"], (await w.TrackAsync("adam akıllı"))!["_id"]);
            var stranger = w.NewUser("stranger");
            await ExpectAsync(stranger, secret, HttpStatusCode.NotFound);
            await ExpectAsync(stranger, global, HttpStatusCode.OK);
            await ExpectAsync(w.Alice, secret, HttpStatusCode.OK);
            await AsTesterAsync(w, w.Alice, async () =>
            {
                await ExpectAsync(w.Alice, secret, HttpStatusCode.NotFound);
                foreach (var (id, expected) in new[] { (secret, HttpStatusCode.NotFound), (global, HttpStatusCode.OK) })
                {
                    using var play = await w.CallApiAsync(HttpMethod.Get, $"/Audio/Play/{w.Home.Id}?audioNameOrId={id}&searchById=true", w.Alice);
                    Check.Equal(expected, play.StatusCode, $"Playing {id} as a global tester");
                }
            });
            await w.Database.Shares.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);

            async Task ExpectAsync(FakeUser user, BsonValue id, HttpStatusCode expected)
            {
                foreach (var (method, path) in new[]
                         {
                             (HttpMethod.Get, $"/Audio/{id}"), (HttpMethod.Head, $"/Audio/{id}"), (HttpMethod.Get, $"/Audio/{id}/ShareToken"),
                             (HttpMethod.Post, $"/Audio/{id}/Share")
                         })
                {
                    using var response = await w.CallApiAsync(method, path, user);
                    Check.Equal(expected, response.StatusCode, $"{method} {path} as {user.Name}");
                }
            }
        }),
        ("web: only members of a server can make the bot join or leave there", async w =>
        {
            foreach (var path in new[] { $"/Audio/JoinGuild/{w.Outside.Id}", $"/Audio/JoinChannel/{World.OutsideVoice}", $"/Audio/Leave/{w.Outside.Id}" })
            {
                using var refused = await w.CallApiAsync(HttpMethod.Get, path, w.Bob);
                Check.Equal(HttpStatusCode.Forbidden, refused.StatusCode, $"{path} as Bob, who is not in the server");
                Check.Contains("member", await refused.Content.ReadAsStringAsync(), "Answer");
                using var allowed = await w.CallApiAsync(HttpMethod.Get, path, w.Alice);
                Check.Equal(HttpStatusCode.OK, allowed.StatusCode, $"{path} as Alice, who is ({await allowed.Content.ReadAsStringAsync()})");
            }
        }),
        ("web: every change is refused for other websites", async w =>
        {
            var id = (await w.TrackAsync("hoppala"))!["_id"];
            foreach (var (method, path) in new[]
                     {
                         (HttpMethod.Post, "/Audio"), (HttpMethod.Post, $"/Audio/{id}/Details"), (HttpMethod.Delete, $"/Audio/{id}"),
                         (HttpMethod.Post, $"/Audio/{id}/Share"), (HttpMethod.Delete, "/Share/abcdefgh")
                     })
            {
                using var response = await w.CallApiAsync(method, path, w.Alice, r => r.Headers.Add("Sec-Fetch-Site", "cross-site"));
                Check.Equal(HttpStatusCode.Forbidden, response.StatusCode, $"{method} {path} from another website");
                using var anonymous = await w.CallApiAsync(method, path, null);
                Check.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode, $"{method} {path} without a login");
            }
        }),
        ("web: a login lasts 60 days after the last visit", async w =>
        {
            using var http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
            var now = DateTimeOffset.UtcNow;
            foreach (var (what, age, lifetime, works, renewed) in new[]
                     {
                         ("from just now", TimeSpan.FromHours(1), 60, true, false), ("from two days ago", TimeSpan.FromDays(2), 60, true, true),
                         ("from 59 days ago", TimeSpan.FromDays(59), 60, true, true), ("from 61 days ago", TimeSpan.FromDays(61), 60, false, false),
                         ("from before this change", TimeSpan.FromDays(6), 14, true, true)
                     })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(w.Bot.Url, "/User/@me/Balance"));
                request.Headers.Add("Cookie", $"{LoginCookie.Name}={LoginCookie.Create(w.Bot, w.Alice, now - age, TimeSpan.FromDays(lifetime))}");
                using var response = await http.SendAsync(request);
                Check.Equal(works ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, response.StatusCode, $"A login {what}");
                var cookie = response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies.Single(c => c.StartsWith(LoginCookie.Name)) : null;
                Check.Equal(renewed, cookie is not null, $"A login {what} is renewed");
                if (cookie is not null)
                {
                    Check.Contains("max-age=5184000;", cookie, "The browser keeps the cookie for 60 days");
                    var ticket = LoginCookie.Read(w.Bot, cookie.Split('=', 2)[1].Split(';')[0])!;
                    Check.That((ticket.Properties.ExpiresUtc!.Value - now).TotalDays is > 59.9 and < 60.1, $"The renewed login ends on {ticket.Properties.ExpiresUtc}.");
                }
            }
        }),

        // Lists from the playback log
        ("web: the sounds a person plays most come first, as they are now", async w =>
        {
            var tracks = new List<BsonDocument>();
            foreach (var name in new[] { "zurna bir", "şarkı", "zurna iki", "ışık" })
            {
                tracks.Add((await w.TrackAsync(name))!);
            }

            var deleted = new BsonDocument(tracks[0]) { ["_id"] = ObjectId.GenerateNewId(), ["Name"] = "silinmiş" };
            var renamed = new BsonDocument(tracks[1]) { ["Name"] = "eski ad", ["Aliases"] = new BsonArray(), ["Tags"] = new BsonArray() };
            await WithLogAsync(w, [(w.Bob, tracks[0], 40), (w.Bob, renamed, 60), (w.Bob, tracks[2], 50), (w.Bob, deleted, 90), (w.Alice, tracks[3], 99)], async () =>
            {
                var frequent = (await w.GetJsonAsync("/Audio/Frequent", w.Bob)).AsArray();
                Check.Equal("şarkı, zurna iki, zurna bir", string.Join(", ", frequent.Take(3).Select(t => t!["name"])), "Most played");
                Check.That(frequent.All(t => (string?)t!["name"] is not ("silinmiş" or "eski ad")), "A deleted track or an old name is in the list.");
                Check.Equal(false, (bool)frequent[0]!["canEdit"]!, "Bob may edit Alice's track");
                var recents = (await w.GetJsonAsync("/Audio/Recents", w.Alice)).AsArray().Select(r => r!["audioTrackDto"]!).ToList();
                Check.That(recents.All(t => (string?)t["name"] is not ("silinmiş" or "eski ad")), "A deleted track or an old name is in the recent sounds.");
                var changed = recents.Single(t => (string?)t["name"] == "şarkı");
                Check.Equal("türkü | müzik", $"{string.Join(",", changed["aliases"]!.AsArray())} | {string.Join(",", changed["tags"]!.AsArray())}", "Aliases and tags in the recent sounds");
                await AsTesterAsync(w, w.Bob, async () =>
                    Check.Equal("zurna iki", (string?)(await w.GetJsonAsync("/Audio/Frequent", w.Bob)).AsArray().First()!["name"], "Most played, of the global tracks"));
            });
        }),
        ("web: at most 30 most played sounds, and 50 recent ones, in the same order as before", async w =>
        {
            var tracks = Enumerable.Range(0, 60).Select(i => new BsonDocument
            {
                { "_id", ObjectId.GenerateNewId() }, { "Name", $"toplu {i}" }, { "Aliases", new BsonArray() }, { "Tags", new BsonArray() },
                { "Path", "res/hoppala.wav" }, { "OwnerId", (long)w.Alice.Id }, { "LastModifiedAt", DateTime.UtcNow.AddDays(-1) },
                { "LastPriceUpdateAt", BsonNull.Value }, { "Price", 0 }, { "IsGlobal", i % 2 == 0 }
            }).ToList();
            await w.Database.Tracks.InsertManyAsync(tracks);
            try
            {
                await WithLogAsync(w, tracks.Select((t, i) => (i % 3 == 0 ? w.Bob : w.Alice, t, 1 + i % 7)).ToArray(), async () =>
                {
                    Check.Equal(20 + 10, (await w.GetJsonAsync("/Audio/Frequent", w.Alice)).AsArray().Count, "Number of most played sounds");
                    await ExpectRecentsAsync(w, w.Alice, false);
                    await AsTesterAsync(w, w.Alice, () => ExpectRecentsAsync(w, w.Alice, true));
                });
            }
            finally
            {
                await w.Database.Tracks.DeleteManyAsync(Builders<BsonDocument>.Filter.In("_id", tracks.Select(t => t["_id"])));
            }
        }),
        ("web: the log has its indexes", async w =>
        {
            await Wait.UntilAsync("the indexes", TimeSpan.FromSeconds(10), async () =>
                (await (await w.Database.PlaybackLogs.Indexes.ListAsync()).ToListAsync()).Count == 3);
            // Reads one entry per track instead of the whole log.
            var plan = await w.Database.Db.RunCommandAsync<BsonDocument>(BsonDocument.Parse("""
                { explain: { aggregate: "audioPlaybackLogs", cursor: {}, pipeline: [
                  { $sort: { "AudioTrack._id": 1, Timestamp: -1 } }, { $group: { _id: "$AudioTrack._id", _v: { $first: "$Timestamp" } } }] } }
                """));
            Check.Contains("DISTINCT_SCAN", plan.ToString(), "Plan for the recent sounds");
        }),

        // Archives
        ("web: *add reads zip, rar and tar archives and says what it did", async w =>
        {
            var outside = Directory.GetFileSystemEntries(w.Bot.Folder).Length;
            var wav = Samples.Wav();
            (string, byte[])[] files =
            [
                ("sesler/Paket BİR.wav", wav), ("../../paket iki.wav", wav), ("__MACOSX/sesler/._Paket BİR.wav", wav), (".DS_Store", wav), ("Thumbs.db", wav),
                ("notlar @everyone.txt", "not a sound"u8.ToArray()), ("hoppala.wav", wav), ("baska/paket bir.mp3", SoundSamples.Mp3)
            ];
            foreach (var (fileName, archive) in new[]
                     {
                         ("pack.zip", SoundSamples.Zip(files)), ("pack.tar", SoundSamples.Tar(files)), ("PACK.TAR.GZ", SoundSamples.GZip(SoundSamples.Tar(files))),
                         ("pack.tgz", SoundSamples.GZip(SoundSamples.Tar(files)))
                     })
            {
                var answer = await w.AskAsync(w.Alice, "*add paket", new FakeAttachment(fileName, archive));
                Check.Equal("""
                            Added 2 sounds. Skipped 3:
                            - `notlar @everyone.txt`: not a sound
                            - `hoppala.wav`: this name already exists
                            - `paket bir.mp3`: this name already exists
                            """.ReplaceLineEndings("\n"), answer.Text, $"Answer for {fileName}");
                Check.Equal("[]", answer.Payload!["allowed_mentions"]?["parse"]?.ToJsonString(), "People who can be pinged by the answer");
                foreach (var name in new[] { "paket bir", "paket iki" })
                {
                    Check.Equal($"res/{name}.wav", (await w.TrackAsync(name))!["Path"].AsString, "Path");
                    Check.That(File.ReadAllBytes(w.InBotFolder($"res/{name}.wav")).SequenceEqual(wav), $"The file of '{name}' is wrong.");
                    await w.ExpectThumbsUpAsync(w.Alice, $"*delete {name}");
                }

                ExpectEmptyTemp(w);
                Check.Equal(outside, Directory.GetFileSystemEntries(w.Bot.Folder).Length, "Files next to the folders of the bot");
            }

            await w.ExpectTextAsync(w.Alice, "*add paket", "Added 2 sounds.", new FakeAttachment("pack.rar", SoundSamples.Rar(("rar bir.wav", wav), ("x\\rar iki.wav", wav))));
            await w.ExpectThumbsUpAsync(w.Alice, "*delete rar bir");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete rar iki");
        }),
        ("web: archives from a Turkish Windows, large lists and broken archives", async w =>
        {
            var turkish = CodePagesEncodingProvider.Instance.GetEncoding(857)!;
            await w.ExpectTextAsync(w.Alice, "*add paket", "Added 1 sound.", new FakeAttachment("a.zip", SoundSamples.Zip(turkish, ("Ağır ŞİİR.wav", Samples.Wav()))));
            await w.ExpectThumbsUpAsync(w.Alice, "*delete ağır şiir");

            // So many that looking closely at each of them would take too long for an answer.
            var many = Enumerable.Range(0, 400).Select(i => ($"{i} {new string('x', 120)}.txt", "text"u8.ToArray())).ToArray();
            var answer = await w.AskAsync(w.Alice, "*add paket", new FakeAttachment("a.zip", SoundSamples.Zip(many)));
            Check.Contains("Nothing was added. Skipped 400:", answer.Text, "Answer for many files");
            Check.Contains(" more", answer.Text[^10..], "End of the answer for many files");

            foreach (var (fileName, content, expected) in new[]
                     {
                         ("a.zip", "no archive at all"u8.ToArray(), "can't be opened"), ("a.rar", Samples.Png(10), "can't be opened"),
                         ("a.tar.gz", new byte[500], "can't be opened"), ("a.zip", SoundSamples.Zip(), "no files"),
                         ("a.7z", Samples.SevenZip[..100], "can't be opened"),
                         ("a.zip", SoundSamples.Zip((".DS_Store", [1])), "no files"),
                         // What is left out must be unpacked too, to get to the next file.
                         ("a.7z", Samples.HugeJunkSevenZip(), "too large"),
                         ("a.tar.gz", SoundSamples.GZip(SoundSamples.TarClaiming("__MACOSX/x", 2L << 30)), "too large"),
                         ("a.tar.gz", SoundSamples.GZip(SoundSamples.Tar(Enumerable.Range(0, 2001).Select(i => ($"{i}.txt", new byte[1])).ToArray())), "too many files")
                     })
            {
                await w.ExpectTextAsync(w.Alice, "*add paket", expected, new FakeAttachment(fileName, content));
                ExpectEmptyTemp(w);
            }
        }),
        ("web: photos and videos in an archive are not sounds", async w =>
        {
            var upload = (await UploadAsync(w, w.Alice, Samples.Wav(), "telefon")).Text;
            var m4a = File.ReadAllBytes(w.InBotFolder("res/telefon.m4a"));
            await DeleteTrackAsync(w, upload);
            var answer = await w.AskAsync(w.Alice, "*add paket", new FakeAttachment("a.zip", SoundSamples.Zip(
                ("IMG_1.heic", Photo("heic")), ("IMG_2.m4a", Photo("mif1")), ("film.mp4", Photo("isom")), ("foto.png", Samples.Png(10)),
                ("telefon bir.m4a", m4a), ("telefon iki", SoundSamples.WebM))));
            Check.Equal("""
                        Added 2 sounds. Skipped 4:
                        - `IMG_1.heic`: not a sound
                        - `IMG_2.m4a`: not a sound
                        - `film.mp4`: not a sound
                        - `foto.png`: not a sound
                        """.ReplaceLineEndings("\n"), answer.Text, "Answer");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete telefon bir");
            await w.ExpectThumbsUpAsync(w.Alice, "*delete telefon iki");
        })
    ];

    /// <summary>Starts like an m4a file, but the kind says what is in it.</summary>
    private static byte[] Photo(string kind) => Samples.Opaque($"\0\0\0\u0018ftyp{kind}", 1000);

    private static async Task<(HttpStatusCode Status, string Text)> UploadAsync(World w, FakeUser? user, byte[]? sound, string? name,
        string[]? aliases = null, string[]? tags = null, string fileName = "blob", bool sayLength = true)
    {
        var form = new MultipartFormDataContent();
        if (sound is not null)
        {
            form.Add(new ByteArrayContent(sound), "file", fileName);
        }

        foreach (var (key, value) in new[] { ("name", name) }.Concat((aliases ?? []).Select(a => ("aliases", (string?)a))).Concat((tags ?? []).Select(t => ("tags", (string?)t))))
        {
            if (value is not null)
            {
                form.Add(new StringContent(value), key);
            }
        }

        return await SendAsync(w, user, "/Audio", form, sayLength);
    }

    private static Task<(HttpStatusCode Status, string Text)> ChangeAsync(World w, FakeUser user, string id, string name, string[] aliases, string[] tags,
        bool? isGlobal = null)
    {
        var form = new MultipartFormDataContent { { new StringContent(name), "name" } };
        if (isGlobal is { } mark)
        {
            form.Add(new StringContent(mark ? "true" : "false"), "isGlobal");
        }

        foreach (var (key, value) in aliases.Select(a => ("aliases", a)).Concat(tags.Select(t => ("tags", t))))
        {
            form.Add(new StringContent(value), key);
        }

        return SendAsync(w, user, $"/Audio/{id}/Details", form, true);
    }

    private static async Task<(HttpStatusCode Status, string Text)> SendAsync(World w, FakeUser? user, string path, HttpContent form, bool sayLength)
    {
        using var response = await w.CallApiAsync(HttpMethod.Post, path, user, r =>
        {
            r.Content = form;
            r.Headers.TransferEncodingChunked = sayLength ? null : true;
        });
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string IdOf(string track) => JsonNode.Parse(track)!["id"]!.ToString();

    private static async Task DeleteTrackAsync(World w, string track)
    {
        using var response = await w.CallApiAsync(HttpMethod.Delete, $"/Audio/{IdOf(track)}", w.Alice);
        Check.Equal(HttpStatusCode.NoContent, response.StatusCode, "Delete");
    }

    private static async Task<string> ShareAsync(World w, FakeUser user, string id)
    {
        using var response = await w.CallApiAsync(HttpMethod.Post, $"/Audio/{id}/Share", user);
        var text = await response.Content.ReadAsStringAsync();
        Check.Equal(HttpStatusCode.OK, response.StatusCode, $"Share ({text})");
        var share = JsonNode.Parse(text)!;
        Check.Equal($"{WebUi}/s/{share["code"]}", (string?)share["url"], "Address of the link");
        return share["code"]!.ToString();
    }

    private static async Task<(HttpStatusCode Status, string Text, HttpResponseMessage Response)> OpenAsync(World w, string path)
    {
        var response = await w.CallApiAsync(HttpMethod.Get, path, null);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response);
    }

    /// <summary>Checks a whole download, a part of it, the cache and the file name.</summary>
    private static async Task ExpectSoundAsync(World w, string path, FakeUser? user, string fileName)
    {
        using var whole = await w.CallApiAsync(HttpMethod.Get, path, user);
        Check.Equal(HttpStatusCode.OK, whole.StatusCode, path);
        Check.Equal("audio/wav", whole.Content.Headers.ContentType!.ToString(), "Type");
        Check.That((await whole.Content.ReadAsByteArrayAsync()).SequenceEqual(Samples.Wav()), "The download differs from the track.");
        Check.That(whole.Content.Headers.ContentDisposition is null, "The browser would save the sound instead of playing it.");
        using var part = await w.CallApiAsync(HttpMethod.Get, path, user, r => r.Headers.Range = new RangeHeaderValue(100, 199));
        Check.Equal(HttpStatusCode.PartialContent, part.StatusCode, "A part");
        Check.That((await part.Content.ReadAsByteArrayAsync()).SequenceEqual(Samples.Wav()[100..200]), "The part differs from the track.");
        using var cached = await w.CallApiAsync(HttpMethod.Get, path, user, r => r.Headers.IfModifiedSince = whole.Content.Headers.LastModified);
        Check.Equal(HttpStatusCode.NotModified, cached.StatusCode, "Second download");
        using var head = await w.CallApiAsync(HttpMethod.Head, path, user);
        Check.Equal((long)Samples.Wav().Length, head.Content.Headers.ContentLength ?? 0, "Length from HEAD");
        using var download = await w.CallApiAsync(HttpMethod.Get, path + "?download=true", user);
        Check.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType, "Download");
        Check.Equal(fileName, download.Content.Headers.ContentDisposition?.FileNameStar, "File name");
    }

    private static void ExpectEmptyTemp(World w)
    {
        Check.Equal("", string.Join(", ", Directory.GetFileSystemEntries(w.InBotFolder("temp")).Select(Path.GetFileName)), "Leftovers in temp");
    }

    private static async Task AsTesterAsync(World w, FakeUser user, Func<Task> action)
    {
        await w.ExpectThumbsUpAsync(w.Owner, $"*setting set global_testers {user.Id}");
        try
        {
            await action();
        }
        finally
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*setting delete global_testers");
        }
    }

    private static async Task RestartAsync(World w)
    {
        w.Home.VoiceChannelOfUser.TryRemove(FakeDiscord.Bot.Id, out _);
        w.Outside.VoiceChannelOfUser.TryRemove(FakeDiscord.Bot.Id, out _);
        await w.StartBotAsync();
    }

    /// <summary>Adds plays to the log and removes them again, because other scenarios count its entries.</summary>
    private static async Task WithLogAsync(World w, (FakeUser User, BsonDocument Track, int Plays)[] plays, Func<Task> action)
    {
        var random = new Random(3);
        var entries = plays.SelectMany(p => Enumerable.Range(0, p.Plays).Select(_ => new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() }, { "Timestamp", DateTime.UtcNow.AddMilliseconds(-random.Next(100_000_000)) }, { "AudioTrack", p.Track },
            { "UserId", (long)p.User.Id }
        })).ToList();
        await w.Database.PlaybackLogs.InsertManyAsync(entries);
        try
        {
            await action();
        }
        finally
        {
            await w.Database.PlaybackLogs.DeleteManyAsync(Builders<BsonDocument>.Filter.In("_id", entries.Select(e => e["_id"])));
        }
    }

    /// <summary>Compares with the whole log, read and sorted here.</summary>
    private static async Task ExpectRecentsAsync(World w, FakeUser user, bool onlyGlobal)
    {
        var visible = (await w.Database.Tracks.Find(onlyGlobal ? new BsonDocument("IsGlobal", true) : []).ToListAsync()).Select(t => t["_id"]).ToHashSet();
        var expected = (await w.Database.PlaybackLogs.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
            .Where(l => visible.Contains(l["AudioTrack"]["_id"]))
            .OrderByDescending(l => l["Timestamp"].ToUniversalTime()).DistinctBy(l => l["AudioTrack"]["_id"]).Take(50)
            .Select(l => $"{l["AudioTrack"]["_id"]} {l["Timestamp"].ToUniversalTime().Ticks}").ToList();
        var recents = (await w.GetJsonAsync("/Audio/Recents", user)).AsArray().Select(r => $"{r!["audioTrackDto"]!["id"]} {r["order"]}").ToList();
        Check.That(expected.Count > 25 && recents.SequenceEqual(expected), $"Recent sounds: expected\n{string.Join("\n", expected)}\ngot\n{string.Join("\n", recents)}");
    }
}
