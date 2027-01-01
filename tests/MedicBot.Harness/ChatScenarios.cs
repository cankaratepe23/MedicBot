using System.Text.Json.Nodes;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MedicBot.Harness;

/// <summary>Dictionaries, and answers to ordinary messages: iftar times and triggers.</summary>
public static class ChatScenarios
{
    private static readonly DateTime Afternoon = new(2027, 2, 16, 16, 31, 40);
    private static int _questions;

    public static readonly (string Name, Func<World, Task> Run)[] All =
    [
        ("chat: tdk shows a Turkish word", async w =>
        {
            var answer = await w.AskAsync(w.Alice, "*tdk KİTAP");
            foreach (var part in new[]
                     {
                         "\nkitap\n", "Origin: Arapça kitāb", "1. *isim* Ciltli veya ciltsiz", "> Ama ben, bir kitap", "(Nurullah Ataç)",
                         "2. Herhangi bir konuda", "> Acaba bir edebiyat", "3. Kutsal kitap"
                     })
            {
                Check.Contains(part, answer.VisibleText, "TDK answer");
            }

            CannotPing(answer);
            await w.ExpectTextAsync(w.Alice, "*tdk ISPARTA gülü", "no meaning");
            Check.Equal("kitap,ısparta gülü", string.Join(',', w.Web.Requests.TakeLast(2)), "Words the service was asked for");
            await w.ExpectTextAsync(w.Alice, "*tdk", "Write a Turkish word");
            await w.ExpectTextAsync(w.Alice, "*tdk " + new string('a', 500), "no meaning");
        }),
        ("chat: define shows an English word", async w =>
        {
            var answer = await w.AskAsync(w.Alice, "*define INDIGO");
            foreach (var part in new[] { "\nindigo\n", "/ˈɪn.dɪ.ɡəʊ/", "noun: 1. A purplish-blue", "2. A blue dye.\n> Dyed with", "3. A plant", "adjective: 1. Having" })
            {
                Check.Contains(part, answer.VisibleText, "English answer");
            }

            Check.That(!answer.VisibleText.Contains("fourth"), "More than three definitions for a part of speech.");
            CannotPing(answer);
            await w.ExpectTextAsync(w.Alice, "*define asdf/../qq?x=1", "no meaning");
            Check.Equal("indigo", w.Web.Requests.Reverse().Skip(1).First(), "Word the service was asked for");
            await w.ExpectTextAsync(w.Alice, "*define", "Write an English word");
        }),
        ("chat: dictionary answers fit into an embed", async w =>
        {
            w.Web.Mode = ServiceMode.Huge;
            await w.ExpectTextAsync(w.Alice, "*tdk kitap", "5. *kkk");
            await w.ExpectTextAsync(w.Alice, "*define indigo", "4ppp");
        }),
        ("chat: services that are down, slow or changed get a friendly answer", async w =>
        {
            foreach (var mode in new[] { ServiceMode.Down, ServiceMode.Nonsense, ServiceMode.Changed, ServiceMode.Slow })
            {
                w.Web.Mode = mode;
                w.SetClock(Afternoon.AddDays(-7).AddMinutes((int)mode));
                await Task.WhenAll(
                    AnswersSlowlyAsync(w, "*tdk kitap", "does not answer"),
                    AnswersSlowlyAsync(w, "*define indigo", "does not answer"),
                    AnswersSlowlyAsync(w, "iftara ne kadar kaldı", "ulaşamıyorum"));
            }

            Check.That(!w.Bot.Log.Contains("could not be answered"), "An exception reached the log.");
        }),

        ("chat: iftar and sahur questions are answered", async w =>
        {
            await AnswersAsync(w, Afternoon, "iftara ne kadar kaldı", "Akşam ezanı 18:36 saatinde okunuyor, yani 2 saat 5 dakika kaldı.");
            await AnswersAsync(w, Afternoon, "iftar kaçta", "Akşam ezanı 18:36 saatinde okunuyor, yani 2 saat 5 dakika kaldı.");
            await AnswersAsync(w, Afternoon, "ezan okundu mu", "Akşam ezanı 18:36 saatinde okunuyor, yani 2 saat 5 dakika kaldı.");
            await AnswersAsync(w, Afternoon, "sahura ne kadar var", "İmsak 06:17 saatinde, yani 13 saat 46 dakika kaldı.");
            await AnswersAsync(w, Afternoon.Date.AddHours(18).AddMinutes(35).AddSeconds(59), "ezan okundu mu?", "Akşam ezanı 18:36 saatinde okunuyor, yani 1 dakika kaldı.");
            await AnswersAsync(w, Afternoon.Date.AddHours(18).AddMinutes(36).AddSeconds(30), "ezan okundu mu", "Okundu! Sahura 11 saat 41 dakika kaldı.");
            await AnswersAsync(w, Afternoon.Date.AddHours(18).AddMinutes(36).AddSeconds(30), "iftar kaçta", "Okundu! Sahura 11 saat 41 dakika kaldı.");
            await AnswersAsync(w, Afternoon.Date.AddHours(18).AddMinutes(36).AddSeconds(30), "iftara ne kadar kaldı", "Akşam ezanı 18:37 saatinde okunuyor, yani 24 saat 1 dakika kaldı.");
            await AnswersAsync(w, new DateTime(2027, 2, 28, 20, 0, 59), "sahura ne kadar kaldı", "İmsak 06:01 saatinde, yani 10 saat 1 dakika kaldı.");
            // After midnight, sahur is on the same day.
            await AnswersAsync(w, Afternoon.Date.AddHours(4).AddMinutes(16).AddSeconds(1), "sahur kaçta bitiyor", "İmsak 06:16 saatinde, yani 2 saat kaldı.");
        }),
        ("chat: iftar questions can be written in many ways", async w =>
        {
            foreach (var question in new[]
                     {
                         "iftara ne kadar kaldi", "İFTARA NE KADAR KALDI", "IFTARA NE KADAR KALDI???", "abi iftara kaç saat var ya", "iftara çok kaldı mı",
                         "aksam ezani ne zaman", "Akşam ezanına ne kadar var", "iftar saat kaçta", "iftar'a kaç dakika kaldı", "akşam ezanı okundu mu",
                         "ezan okundumu", "biliyor musun iftara ne kadar kaldı", "Musa iftara ne kadar kaldı", $"<@{FakeDiscord.Bot.Id}> iftara ne kadar kaldı"
                     })
            {
                await AnswersAsync(w, Afternoon, question, "Akşam ezanı 18:36 saatinde okunuyor, yani 2 saat 5 dakika kaldı.");
            }

            await AnswersAsync(w, Afternoon, "imsak ne zaman", "İmsak 06:17 saatinde, yani 13 saat 46 dakika kaldı.");
            await AnswersAsync(w, Afternoon, "SAHURA KAC SAAT KALDI", "İmsak 06:17 saatinde");
        }),
        ("chat: a province in an iftar question selects the city", async w =>
        {
            await AnswersAsync(w, Afternoon, "iftara ne kadar kaldı ankara", "Ankara: Akşam ezanı 18:21 saatinde okunuyor, yani 1 saat 50 dakika kaldı.");
            foreach (var (text, province) in new[]
                     {
                         ("Ankara'da iftar kaçta", "Ankara"), ("ankarada iftar kacta", "Ankara"), ("izmir’de iftara ne kadar var", "İzmir"), ("IZMIRDE iftar kaçta", "İzmir"),
                         ("sanliurfa iftara ne kadar kaldi", "Şanlıurfa"), ("urfada iftar ne zaman", "Şanlıurfa"), ("Muş'ta sahur kaçta", "Muş"),
                         ("istanbulda iftar kaçta", "İstanbul"), ("van iftar kaçta", "Van")
                     })
            {
                await AnswersAsync(w, Afternoon, text, $"{province}: ");
                Check.That(w.Web.Requests.Any(r => r.StartsWith(province + " ")), $"The service was not asked for {province}.");
            }
        }),
        ("chat: a question that starts with the name of the iftar command is answered", async w =>
        {
            const string expected = "Akşam ezanı 18:36 saatinde okunuyor, yani 2 saat 5 dakika kaldı.";
            await AnswersAsync(w, Afternoon, $"<@{FakeDiscord.Bot.Id}> iftar kaçta", expected);
            await AnswersAsync(w, Afternoon, $"<@{FakeDiscord.Bot.Id}> iftar ne zaman ankara", "Ankara: Akşam ezanı 18:21");
            await w.ExpectTextAsync(w.Alice, $"<@{FakeDiscord.Bot.Id}> iftar off", "permission");
            await w.ExpectTextAsync(w.Alice, $"<@{FakeDiscord.Bot.Id}> iftar çok güzeldi", "permission");
        }),
        ("chat: other words around an iftar question do not stop the answer", async w =>
        {
            foreach (var question in new[]
                     {
                         "iftara ne kadar kaldı yarın sınav var", "iftara ne kadar kaldı, bu arada yarın maç var", "iftara ne kadar kaldı menüde ne var",
                         "dün çok zordu, iftara daha ne kadar var", "ne kadar kaldı iftara yarın tutmayacağım", "iftara çok kaldı mı kaç kişiyiz"
                     })
            {
                await AnswersAsync(w, Afternoon, question, "Akşam ezanı 18:36 saatinde okunuyor, yani 2 saat 5 dakika kaldı.");
            }
        }),
        ("chat: provinces can have any usual ending", async w =>
        {
            foreach (var (text, province) in new[]
                     {
                         ("ankaradayım iftara ne kadar kaldı", "Ankara"), ("izmirdeyiz iftar kaçta", "İzmir"), ("ankaralılar iftar kaçta", "Ankara"),
                         ("vanın iftar saati kaç", "Van"), ("KARSTAYIZ iftar kaçta", "Kars"), ("bursadakiler iftar kaçta", "Bursa"),
                         ("konyalıyım iftar ne zaman", "Konya"), ("trabzondayken iftar kaçtaydı", "Trabzon"), ("adanadasınız iftar kaçta", "Adana")
                     })
            {
                await AnswersAsync(w, Afternoon, text, $"{province}: ");
            }

            // Words that only look like a province with an ending.
            foreach (var word in new[] { "biliyor musunuz", "buna karşın", "karşıdakiler", "uşaklar", "su içelim", "vandallar", "aydınlık", "bölün" })
            {
                w.SetClock(Afternoon.AddMilliseconds(-++_questions));
                Check.Equal("Akşam ezanı 18:36 saatinde okunuyor, yani 2 saat 5 dakika kaldı.",
                    (await w.AskAsync(w.Alice, $"{word} iftara ne kadar kaldı")).Text, $"Answer with '{word}'");
            }
        }),
        ("chat: iftar questions work in direct messages", async w =>
        {
            w.SetClock(Afternoon);
            Check.Contains("18:36", (await w.AskInAsync(w.Alice.Id, w.Alice, "iftar kaçta")).Text, "Answer in a direct message");
            w.SetClock(Afternoon.AddMilliseconds(-1));
            Check.Contains("18:36", (await w.AskInAsync(w.Alice.Id, w.Alice, $"<@{FakeDiscord.Bot.Id}> iftar kaçta")).Text, "Answer after a mention");
        }),
        ("chat: only real iftar questions are answered", async w =>
        {
            // A day without an answer so far, so the limit per channel can't be the reason for the silence.
            w.SetClock(Afternoon.AddDays(-3));
            await w.ExpectSilenceAsync(async () =>
            {
                foreach (var text in new[]
                         {
                             "iftar çok güzeldi", "ne kadar kaldı", "ezan kaçta", "öğle ezanı okundu mu", "iftara kaç kişi geliyor", "iftar menüsü ne kadar",
                             "iftarlık kaç lira", "yarın iftar kaçta", "yarın iftara ne kadar kaldı", "iftara yarın ne kadar var", "iftara ne kadar para kaldı", "iftardan yemek kaldı mı", "*iftara ne kadar kaldı", "$iftara ne kadar kaldı",
                             "iftara ne kadar kaldı " + new string('a', 120)
                         })
                {
                    await w.Discord.SayAsync(w.Alice, World.Text, text);
                }

                await w.Discord.SayAsync(w.OtherBot, World.Text, "iftara ne kadar kaldı");
            }, "messages that are not iftar questions");
        }),
        ("chat: iftar answers have a limit per channel, and days are remembered", async w =>
        {
            // A day that no other scenario uses.
            var day = new DateTime(2027, 2, 3, 12, 0, 0);
            w.SetClock(day);
            await w.ExpectTextAsync(w.Alice, "iftar kaçta", "18:23");
            var requests = w.Web.Requests.Count;
            w.SetClock(day.AddSeconds(4));
            await w.ExpectSilenceAsync(() => w.Discord.SayAsync(w.Bob, World.Text, "iftar kaçta"), "a second question in the same seconds");
            await w.AskInAsync(World.OutsideText, w.Alice, "iftar kaçta");
            w.SetClock(day.AddSeconds(5));
            await w.ExpectTextAsync(w.Bob, "iftar kaçta", "18:23");
            Check.Equal(requests, w.Web.Requests.Count, "Requests for a day that is known");
        }),
        ("chat: iftar answers can be switched off per server", async w =>
        {
            w.SetClock(Afternoon.AddHours(1));
            await w.ExpectTextAsync(w.Alice, "*iftar off", "permission");
            await w.ExpectTextAsync(w.Owner, "*iftar", "**on**");
            await w.ExpectThumbsUpAsync(w.Owner, "*iftar off");
            await w.ExpectTextAsync(w.Owner, "*iftar", "**off**");
            await w.ExpectSilenceAsync(() => w.Discord.SayAsync(w.Alice, World.Text, "iftar kaçta"), "an iftar question while it is off");
            Check.Contains("18:36", (await w.AskInAsync(World.OutsideText, w.Alice, "iftar kaçta")).Text, "Answer in the other server");
            await w.ExpectThumbsUpAsync(w.Owner, "*iftar on");
            await w.ExpectTextAsync(w.Alice, "iftar kaçta", "18:36");
        }),

        ("chat: triggers answer whole phrases in any case", async w =>
        {
            await w.ExpectTextAsync(w.Alice, "*trigger add iyi geceler | sana da", "permission");
            await w.ExpectTextAsync(w.Alice, "*trigger list", "permission");
            await w.ExpectTextAsync(w.Owner, "*trigger list", "no triggers");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add İyi  Işıl | Sana da Işıl @everyone | <@1>");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add HI Bob | hello");
            CannotPing(await w.AskAsync(w.Owner, "*trigger list"));
            await w.ExpectSilenceAsync(async () =>
            {
                await w.Discord.SayAsync(w.Alice, World.Text, "iyi ışıldak");
                await w.Discord.SayAsync(w.Alice, World.Text, "ne iyi, ışıl ışıl");
                await w.Discord.SayAsync(w.Alice, World.Text, "chi bob");
                await w.Discord.SayAsync(w.OtherBot, World.Text, "iyi ışıl");
                await w.Discord.SayAsync(w.Alice, World.OutsideText, "iyi ışıl");
                await w.Discord.SayAsync(w.Owner, World.Text, "*nosuchcommand iyi ışıl");
            }, "messages without the phrase, from bots, in another server and in commands");
            var answer = await w.AskAsync(w.Alice, "çok İYİ IŞIL!");
            Check.Equal("Sana da Işıl @everyone | <@1>", answer.Text, "Reply");
            CannotPing(answer);
            await w.ExpectTextAsync(w.Alice, "hi bob", "hello");
            // A command after a mention of the bot is not an ordinary message. Later, when the phrase could be answered again.
            w.SetClock(Afternoon.AddYears(1));
            var answers = w.Discord.Mark();
            await w.ExpectThumbsUpAsync(w.Owner, $"<@{FakeDiscord.Bot.Id}> trigger remove iyi ışıl");
            await w.ExpectTextAsync(w.Owner, "*trigger remove iyi ışıl", "no such phrase");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove hi bob");
            Check.Equal(3, w.Discord.ActionsSince(answers).Count, "Answers to the remove commands");
            await w.ExpectTextAsync(w.Owner, "*trigger list", "no triggers");
        }),
        ("chat: triggers match capitals from Turkish and English keyboards", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add good night ışıl | sleep well");
            var minute = 0;
            foreach (var text in new[] { "good night ışıl", "GOOD NIGHT IŞIL", "GOOD NİGHT IŞIL", "ok Good Night Işıl!" })
            {
                w.SetClock(Afternoon.AddMinutes(++minute));
                await w.ExpectTextAsync(w.Alice, text, "sleep well");
            }

            w.SetClock(Afternoon.AddMinutes(++minute));
            await w.ExpectSilenceAsync(async () =>
            {
                await w.Discord.SayAsync(w.Alice, World.Text, "good night işil");
                await w.Discord.SayAsync(w.Alice, World.Text, "GOOD NIGHT IŞILDAK");
            }, "other letters and longer words");
            await w.ExpectTextAsync(w.Owner, "*trigger add GOOD NIGHT IŞIL | sleep well", "already");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove GOOD NIGHT IŞIL");
        }),
        ("chat: a trigger answers once per channel every 30 seconds, with one of its replies", async w =>
        {
            foreach (var reply in new[] { "bir", "iki", "üç" })
            {
                await w.ExpectThumbsUpAsync(w.Owner, $"*trigger add naber | {reply}");
            }

            await w.ExpectTextAsync(w.Owner, "*trigger add NABER | iki", "already");
            await w.ExpectTextAsync(w.Owner, "*trigger list", "`naber`: bir / iki / üç (3 replies)");
            w.SetClock(Afternoon);
            var seen = new HashSet<string> { (await w.AskAsync(w.Alice, "naber")).Text };
            w.SetClock(Afternoon.AddSeconds(29));
            await w.ExpectSilenceAsync(() => w.Discord.SayAsync(w.Bob, World.Text, "naber"), "the phrase again after 29 seconds");
            for (var i = 1; i < 60 && seen.Count < 3; i++)
            {
                w.SetClock(Afternoon.AddSeconds(30 * i));
                seen.Add((await w.AskAsync(w.Alice, "naber")).Text);
            }

            Check.Equal(3, seen.Count, "Different replies");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove naber");
        }),
        ("chat: triggers have limits", async w =>
        {
            await w.ExpectTextAsync(w.Owner, "*trigger", "trigger add <phrase> | <reply>");
            await w.ExpectTextAsync(w.Owner, "*trigger add naber", "trigger add <phrase> | <reply>");
            await w.ExpectTextAsync(w.Owner, "*trigger add ab | reply", "3 to 100");
            await w.ExpectTextAsync(w.Owner, "*trigger add naber |  ", "1 to 500");
            await w.ExpectTextAsync(w.Owner, "*trigger add naber | " + new string('a', 501), "1 to 500");
            await w.ExpectTextAsync(w.Owner, "*trigger add naber | Play: ", "name of a track");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add naber | " + new string('a', 500));
            for (var i = 1; i < 50; i++)
            {
                await w.ExpectThumbsUpAsync(w.Owner, $"*trigger add {new string('p', 95)}{i:00} | {new string('r', 100)}");
            }

            await w.ExpectTextAsync(w.Owner, "*trigger add one more | reply", "50 phrases");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add naber | another reply");
            var mark = w.Discord.Mark();
            await w.Discord.SayAsync(w.Owner, World.Text, "*trigger list");
            await Wait.UntilAsync("the whole list", () => w.Discord.ActionsSince(mark).Any(a => a.Text.Contains("p49")));
            var stored = await w.Database.Db.GetCollection<BsonDocument>("chatSettings").Find(new BsonDocument("_id", (long)w.Home.Id)).FirstAsync();
            Check.Equal(50, stored["Triggers"].AsBsonArray.Count, "Stored phrases");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove naber");
            for (var i = 1; i < 50; i++)
            {
                await w.ExpectThumbsUpAsync(w.Owner, $"*trigger remove {new string('p', 95)}{i:00}");
            }
        }),
        ("chat: a trigger plays a track for the person who wrote, only while the bot is in voice", async w =>
        {
            await w.Discord.MoveAsync(w.Alice, w.Home, World.Voice);
            await Scenarios.LeaveIfJoinedAsync(w);
            await w.SetPointsAsync(w.Alice, 15);
            await w.SetPointsAsync(w.Bob, 0);
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add çal bakalım | Play: hoppala");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add yok bu | play: dosyasız");
            await w.ExpectSilenceAsync(() => w.Discord.SayAsync(w.Alice, World.Text, "çal bakalım"), "a trigger while the bot is not in voice");
            await w.ExpectThumbsUpAsync(w.Owner, $"*join <#{World.Voice}>");
            var started = w.Lavalink.Started.Count;
            var mark = w.Discord.Mark();
            await w.Discord.SayAsync(w.Alice, World.Text, "hadi ÇAL BAKALIM");
            await Wait.UntilAsync("the track to start", () => w.Lavalink.Started.Count > started);
            Check.Contains("hoppala", w.Lavalink.Started[started].File, "Track");
            await w.PlaysLoggedAsync();
            Check.That(await w.PointsAsync(w.Alice) is >= 5 and < 10, "The person who wrote the phrase did not pay 10 points.");
            await w.ExpectSilenceAsync(async () =>
            {
                w.SetClock(DateTime.UtcNow.AddHours(3).AddMinutes(1));
                await w.Discord.SayAsync(w.Bob, World.Text, "çal bakalım");
                await w.Discord.SayAsync(w.Owner, World.Text, "yok bu");
            }, "a person without points, and a track without a file");
            Check.Equal(0, w.Discord.ActionsSince(mark).Count, "Messages about played triggers");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove çal bakalım");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove yok bu");
            await Scenarios.LeaveIfJoinedAsync(w);
        }),
        ("chat: slow services do not hold up commands", async w =>
        {
            w.Web.Mode = ServiceMode.Slow;
            w.SetClock(Afternoon.AddDays(-9));
            var question = AnswersSlowlyAsync(w, "iftara ne kadar kaldı", "ulaşamıyorum");
            await w.Discord.SayAsync(w.Alice, World.Text, "*tdk kitap");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await w.ExpectTextAsync(w.Alice, "*setting get default_score", "10");
            Check.That(watch.ElapsedMilliseconds < 1000, $"The command took {watch.ElapsedMilliseconds} ms.");
            await question;
        }),
        ("chat: triggers and the iftar switch survive a restart", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add selam millet | aleyküm selam");
            await w.ExpectThumbsUpAsync(w.Owner, "*iftar off");
            await w.StartBotAsync();
            await w.ExpectTextAsync(w.Alice, "selam millet", "aleyküm selam");
            await w.ExpectTextAsync(w.Owner, "*iftar", "**off**");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove selam millet");
            await w.ExpectThumbsUpAsync(w.Owner, "*iftar on");
        }),
        ("chat: ordinary messages are handled while the settings cannot be read", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add selam millet | aleyküm selam");
            // A view that always fails stands in for a database that does not answer.
            await w.Database.Db.RenameCollectionAsync("chatSettings", "chatSettingsAside");
            await w.Database.Db.RunCommandAsync<BsonDocument>(
                """{ create: "chatSettings", viewOn: "botSettings", pipeline: [{ $addFields: { Broken: { $toInt: "no number" } } }] }""");
            await w.StartBotAsync();
            w.SetClock(Afternoon);
            for (var i = 0; i < 10; i++)
            {
                await w.Discord.SayAsync(w.Alice, World.Text, "selam millet");
            }

            await w.ExpectTextAsync(w.Alice, "iftar kaçta", "18:36");
            await w.ExpectTextAsync(w.Owner, "*iftar off", "database does not answer");
            await w.SettleAsync();
            Check.Equal(1, w.Bot.Log.Split("could not be loaded").Length - 1, "Log entries about the settings");
            Check.That(!w.Bot.Log.Contains("could not be answered"), "An ordinary message failed.");

            await w.Database.Db.DropCollectionAsync("chatSettings");
            await w.Database.Db.RenameCollectionAsync("chatSettingsAside", "chatSettings");
            w.SetClock(Afternoon.AddMinutes(1));
            await w.ExpectTextAsync(w.Alice, "selam millet", "aleyküm selam");
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove selam millet");
        }),
        ("chat: iftar questions do not wait long for the settings", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*iftar on");
            await w.Database.Db.RenameCollectionAsync("chatSettings", "chatSettingsAside");
            await w.Database.Db.RunCommandAsync<BsonDocument>("""
                { create: "chatSettings", viewOn: "botSettings", pipeline: [{ $limit: 1 },
                  { $addFields: { Slow: { $function: { body: "function() { sleep(6000); return 1; }", args: [], lang: "js" } } } }] }
                """);
            await w.StartBotAsync();
            w.SetClock(Afternoon);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await w.ExpectTextAsync(w.Alice, "iftar kaçta", "18:36");
            Check.That(watch.ElapsedMilliseconds is > 1500 and < 4000, $"The answer took {watch.ElapsedMilliseconds} ms.");
            await w.Database.Db.DropCollectionAsync("chatSettings");
            await w.Database.Db.RenameCollectionAsync("chatSettingsAside", "chatSettings");
            await w.StartBotAsync();
        }),
        ("chat: broken settings of one server do not touch the others", async w =>
        {
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger add selam millet | aleyküm selam");
            var broken = new BsonDocument { { "_id", (long)w.Outside.Id }, { "Triggers", "not a list" } };
            var settings = w.Database.Db.GetCollection<BsonDocument>("chatSettings");
            await settings.ReplaceOneAsync(new BsonDocument("_id", (long)w.Outside.Id), broken, new ReplaceOptions { IsUpsert = true });
            await w.StartBotAsync();
            w.SetClock(Afternoon);
            await w.ExpectTextAsync(w.Alice, "selam millet", "aleyküm selam");
            Check.Contains("18:36", (await w.AskInAsync(World.OutsideText, w.Alice, "iftar kaçta")).Text, "Answer in the server with broken settings");
            Check.Contains("database does not answer", (await w.AskInAsync(World.OutsideText, w.Owner, "*iftar off")).Text, "Answer to a change");
            Check.Equal(broken, await settings.Find(new BsonDocument("_id", (long)w.Outside.Id)).FirstAsync(), "The broken settings, which nobody may overwrite");
            await settings.DeleteOneAsync(new BsonDocument("_id", (long)w.Outside.Id));
            await w.ExpectThumbsUpAsync(w.Owner, "*trigger remove selam millet");
            await w.StartBotAsync();
        })
    ];

    /// <summary>Asks at a time in Turkey. Each question is a moment earlier than the last one, so the limit per channel does not apply.</summary>
    private static async Task AnswersAsync(World w, DateTime at, string question, string expected)
    {
        w.SetClock(at.AddMilliseconds(-++_questions));
        Check.Contains(expected, (await w.AskAsync(w.Alice, question)).Text, $"Answer to '{question}'");
    }

    private static async Task AnswersSlowlyAsync(World w, string text, string expected)
    {
        var mark = w.Discord.Mark();
        var id = await w.Discord.SayAsync(w.Alice, World.Text, text);
        BotAction? answer = null;
        await Wait.UntilAsync($"an answer to '{text}'", () => (answer = w.Discord.ActionsSince(mark).Find(a => a.ReplyTo == id)) is not null, 8);
        Check.Contains(expected, answer!.VisibleText, $"Answer to '{text}'");
    }

    private static void CannotPing(BotAction answer)
    {
        var allowed = answer.Payload?["allowed_mentions"];
        Check.That(allowed is not null && allowed["parse"] is not JsonArray { Count: > 0 } && allowed["users"] is not JsonArray { Count: > 0 } &&
                   allowed["roles"] is not JsonArray { Count: > 0 } && allowed["replied_user"]?.ToString() is null or "false",
            $"The answer can ping people: {answer.Payload?.ToJsonString()}");
    }
}
