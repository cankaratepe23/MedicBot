using System.Net;
using System.Text.Json;
using Serilog;

namespace MedicBot.Chat;

/// <summary>Asks the web services of the chat features. Services that are down, slow or changed are an answer too: null.</summary>
public class ChatWebClient(IHttpClientFactory httpClientFactory)
{
    public const string HttpClientName = "chat";

    public static void Configure(HttpClient client)
    {
        client.Timeout = TimeSpan.FromSeconds(5);
        client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; DiscordBot/1.0)");
    }

    public async Task<JsonElement?> GetAsync(string baseUrl, string path)
    {
        try
        {
            using var response = await httpClientFactory.CreateClient(HttpClientName).GetAsync($"{baseUrl.TrimEnd('/')}/{path}");
            // The English dictionary answers 404 for words it does not know.
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                response.EnsureSuccessStatusCode();
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
            return document.RootElement.Clone();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or UriFormatException or InvalidOperationException)
        {
            Log.Warning("{Service} gave no useful answer: {Reason}", baseUrl, e.Message);
            return null;
        }
    }
}
