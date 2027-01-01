using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MedicBot.Harness;

public enum ServiceMode { Works, Down, Slow, Nonsense, Changed, Huge }

/// <summary>The dictionaries (TDK, dictionaryapi.dev) and the prayer times (Aladhan) that the bot asks.</summary>
public sealed class FakeWebServices
{
    public ServiceMode Mode { get; set; }

    /// <summary>What the bot asked for: a word, or a city and a date.</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    public Task<IResult> TurkishAsync(HttpRequest request) => AnswerAsync(request, request.Query["ara"].ToString(), word => word switch
    {
        "kitap" when Mode == ServiceMode.Huge => HugeTurkish(),
        "kitap" => Results.Text(Kitap, "text/html; charset=UTF-8"),
        _ => Results.Text("""{"error":"Sonuç bulunamadı"}""", "text/html; charset=UTF-8")
    });

    public Task<IResult> EnglishAsync(HttpRequest request, string word) => AnswerAsync(request, word, _ => word switch
    {
        "indigo" when Mode == ServiceMode.Huge => HugeEnglish(),
        "indigo" => Results.Text(Indigo, "application/json"),
        _ => Results.Text("""{"title":"No Definitions Found","message":"Sorry pal, we couldn't find definitions for the word you were looking for.","resolution":"You can try the search again at later time or head to the web instead."}""",
            "application/json", statusCode: 404)
    });

    /// <summary>
    ///     Every day is different, to see which one the bot asked for: on the 16th, İmsak is 06:16 and the evening call 18:36.
    ///     Ankara is 15 minutes earlier. Like the real service, "Imsak" is ten minutes before what Diyanet means.
    /// </summary>
    public Task<IResult> PrayerTimesAsync(HttpRequest request, string date)
    {
        var city = request.Query["city"].ToString();
        return AnswerAsync(request, $"{city} {date}", _ =>
        {
            if (request.Query["country"] != "Turkey" || request.Query["method"] != "13")
            {
                return Results.Text("""{"code":400,"status":"BAD_REQUEST","data":"Wrong country or method."}""", "application/json", statusCode: 400);
            }

            var day = DateOnly.ParseExact(date, "dd-MM-yyyy", CultureInfo.InvariantCulture).Day;
            var fajr = new TimeOnly(6, day).AddMinutes(city == "Ankara" ? -15 : 0);
            var timings = new JsonObject
            {
                ["Fajr"] = $"{fajr:HH:mm}", ["Sunrise"] = "08:00", ["Dhuhr"] = "13:13", ["Asr"] = "15:33", ["Sunset"] = "18:00",
                ["Maghrib"] = $"{fajr.AddMinutes(12 * 60 + 20):HH:mm} (+03)", ["Isha"] = "20:00", ["Imsak"] = $"{fajr.AddMinutes(-10):HH:mm}"
            };
            return Results.Text(new JsonObject { ["code"] = 200, ["status"] = "OK", ["data"] = new JsonObject { ["timings"] = timings } }.ToJsonString(),
                "application/json");
        });
    }

    private async Task<IResult> AnswerAsync(HttpRequest request, string asked, Func<string, IResult> answer)
    {
        Requests.Enqueue(asked);
        if (request.Headers.UserAgent.Count == 0)
        {
            return Results.StatusCode(403);
        }

        switch (Mode)
        {
            case ServiceMode.Down:
                return Results.StatusCode(503);
            case ServiceMode.Slow:
                await Task.Delay(TimeSpan.FromSeconds(20), request.HttpContext.RequestAborted).ContinueWith(_ => { });
                return Results.StatusCode(503);
            case ServiceMode.Nonsense:
                return Results.Text("<html>We moved!</html>", "text/html");
            case ServiceMode.Changed:
                return Results.Text("""[{"madde":5,"anlamlarListe":{"a":1},"meanings":[null,{"definitions":"none"}],"data":[]},null,7]""", "application/json");
            default:
                return answer(asked);
        }
    }

    private static IResult HugeTurkish()
    {
        var meanings = Enumerable.Range(0, 30).Select(_ => (JsonNode)new JsonObject
        {
            ["anlam"] = new string('a', 5000), ["ozelliklerListe"] = new JsonArray(new JsonObject { ["tam_adi"] = new string('k', 500) }),
            ["orneklerListe"] = new JsonArray(new JsonObject
                { ["ornek"] = new string('o', 5000), ["yazar"] = new JsonArray(new JsonObject { ["tam_adi"] = new string('y', 500) }) })
        }).ToArray();
        return Results.Text(new JsonArray(new JsonObject { ["madde"] = new string('m', 500), ["lisan"] = new string('l', 5000), ["anlamlarListe"] = new JsonArray(meanings) }).ToJsonString(),
            "text/html; charset=UTF-8");
    }

    private static IResult HugeEnglish()
    {
        var meanings = Enumerable.Range(0, 30).Select(i => (JsonNode)new JsonObject
        {
            ["partOfSpeech"] = i + new string('p', 500),
            ["definitions"] = new JsonArray(Enumerable.Range(0, 9).Select(_ => (JsonNode)new JsonObject { ["definition"] = new string('d', 5000), ["example"] = new string('e', 5000) }).ToArray())
        }).ToArray();
        return Results.Text(new JsonArray(new JsonObject { ["word"] = new string('w', 500), ["phonetic"] = new string('f', 5000), ["meanings"] = new JsonArray(meanings) }).ToJsonString(),
            "application/json");
    }

    // A real answer of sozluk.gov.tr, shortened.
    private const string Kitap = """
        [{"madde_id":"27874","kac":"0","on_taki":null,"madde":"kitap","anlam_say":"3","taki":"bı","lisan_kodu":"11","lisan":"Arapça kitāb","telaffuz":"",
        "birlesikler":"kitap açacağı, kitap kurdu","anlamlarListe":[
        {"anlam_id":"52009","anlam_sira":"1","fiil":"0","anlam":"Ciltli veya ciltsiz olarak bir araya getirilmiş, basılı veya yazılı kâğıt yaprakların bütünü; betik",
        "orneklerListe":[{"ornek_id":"51732","ornek":"Ama ben, bir kitap üzerine bir fikir edinmek istedim mi o kitabı kendim okurum.","yazar":[{"yazar_id":"42","tam_adi":"Nurullah Ataç","kisa_adi":"N. Ataç"}]}],
        "ozelliklerListe":[{"ozellik_id":"19","tur":"3","tam_adi":"isim","kisa_adi":"a."}]},
        {"anlam_id":"52010","anlam_sira":"2","fiil":"0","anlam":"Herhangi bir konuda yazılmış eser","anlam_html":null,
        "orneklerListe":[{"ornek_id":"9890","ornek":"Acaba bir edebiyat kitabında hazır bir tarif bulamaz mıyız?","yazar":null}]},
        {"anlam_id":"52011","anlam_sira":"3","fiil":"0","anlam":"Kutsal kitap","anlam_html":null}],
        "atasozu":[{"madde_id":"27876","madde":"kitaba el basmak"}]}]
        """;

    // In the form of a real answer of dictionaryapi.dev.
    private const string Indigo = """
        [{"word":"indigo","phonetics":[{"audio":""},{"text":"/ˈɪn.dɪ.ɡəʊ/","audio":""}],"meanings":[
        {"partOfSpeech":"noun","definitions":[{"definition":"A purplish-blue color.","synonyms":[],"antonyms":[]},{"definition":"A blue dye.","example":"Dyed with indigo."}]},
        {"partOfSpeech":"adjective","definitions":[{"definition":"Having a deep purplish-blue color."}]}],"sourceUrls":["https://en.wiktionary.org/wiki/indigo"]},
        {"word":"indigo","meanings":[{"partOfSpeech":"noun","definitions":[{"definition":"A plant that gives the dye."},{"definition":"A fourth one."}]}]}]
        """;
}
