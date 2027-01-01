using System.Runtime.Loader;
using Lavalink4NET;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

[assembly: HostingStartup(typeof(MedicBot.Harness.Hooks.HarnessHostingStartup))]

/// <summary>
///     Loaded into the unmodified bot through DOTNET_STARTUP_HOOKS. Runs before the bot's own Main.
/// </summary>
internal class StartupHook
{
    public static void Initialize()
    {
        // Last line of defence: never start a harness bot that points at a database on another machine.
        var mongo = Environment.GetEnvironmentVariable("MedicBot_MongoDb__ConnectionString") ?? "";
        if (!mongo.StartsWith("mongodb://127.0.0.1:", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("[harness] Refusing to start: the MongoDB connection string is not a local one.");
            Environment.Exit(97);
        }

        // ASP.NET Core loads hosting startup assemblies by name, and this one is not in the bot's folder.
        var self = typeof(StartupHook).Assembly;
        AssemblyLoadContext.Default.Resolving += (_, name) => name.Name == self.GetName().Name ? self : null;
    }
}

namespace MedicBot.Harness.Hooks
{
    /// <summary>Points the bot's Discord and Lavalink connections at the harness, and blocks the internet.</summary>
    public sealed class HarnessHostingStartup : IHostingStartup
    {
        public void Configure(IWebHostBuilder builder)
        {
            var fake = new Uri(Environment.GetEnvironmentVariable("HARNESS_URL")
                               ?? throw new InvalidOperationException("HARNESS_URL is not set."));

            builder.ConfigureServices(services =>
            {
                services.ConfigureHttpClientDefaults(http =>
                    http.AddHttpMessageHandler(() => new RedirectToHarnessHandler(fake)));

                // The default is the real user profile, whatever APPDATA says.
                services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo("profile"));

                services.AddSingleton<TimeProvider, HarnessClock>();

                services.PostConfigure<AudioServiceOptions>(options =>
                {
                    options.BaseAddress = fake;
                    options.WebSocketUri = new Uri($"ws://{fake.Authority}/v4/websocket");
                });
            });
        }
    }

    /// <summary>The time a scenario has set, or the real one. See World.SetClock.</summary>
    internal sealed class HarnessClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            try
            {
                return new DateTimeOffset(long.Parse(File.ReadAllText("harness-clock.txt")), TimeSpan.Zero);
            }
            catch (FileNotFoundException)
            {
                return base.GetUtcNow();
            }
        }
    }

    internal sealed class RedirectToHarnessHandler(Uri fake) : DelegatingHandler
    {
        private static readonly HashSet<string> DiscordHosts = ["discord.com", "cdn.discordapp.com", "media.discordapp.net"];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (DiscordHosts.Contains(uri.Host))
            {
                request.RequestUri = new UriBuilder(uri) { Scheme = fake.Scheme, Host = fake.Host, Port = fake.Port }.Uri;
            }
            else if (!uri.IsLoopback)
            {
                throw new HttpRequestException($"[harness] Blocked a request to {uri.Host}: the harness has no internet access.");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
