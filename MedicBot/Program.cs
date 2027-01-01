using System.Net;
using AspNet.Security.OAuth.Discord;
using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Exceptions;
using DSharpPlus.Extensions;
using DSharpPlus.Interactivity;
using DSharpPlus.Interactivity.Enums;
using DSharpPlus.Interactivity.Extensions;
using Lavalink4NET.Extensions;
using MedicBot.Chat;
using MedicBot.Commands;
using MedicBot.EventHandler;
using MedicBot.Hosting;
using MedicBot.Hub;
using MedicBot.Manager;
using MedicBot.Options;
using MedicBot.Repository;
using MedicBot.Utils;
using MedicBot.Voice;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Logging.Console;
using MongoDB.Driver;
using Serilog;
using Serilog.Extensions.Logging;

namespace MedicBot;

internal static class Program
{
    private static void Main()
    {
        ConfigureAsync().GetAwaiter().GetResult();
    }

    private static async Task ConfigureAsync()
    {
        #region WebApp Config

        var builder = WebApplication.CreateBuilder();
        WriteStartupDebug("Host environment: {EnvironmentName}", builder.Environment.EnvironmentName);
        WriteStartupDebug("Raw ASPNETCORE_ENVIRONMENT: {Value}", GetNonEmptyEnvironmentVariable("ASPNETCORE_ENVIRONMENT"));
        WriteStartupDebug("Raw DOTNET_ENVIRONMENT: {Value}", GetNonEmptyEnvironmentVariable("DOTNET_ENVIRONMENT"));
        WriteStartupDebug("Raw DOTNET_LAUNCH_PROFILE: {Value}", GetNonEmptyEnvironmentVariable("DOTNET_LAUNCH_PROFILE"));
        WriteStartupDebug("Configuration sources: {Sources}", string.Join(", ", builder.Configuration.Sources.Select(source => source.GetType().Name)));
        builder.Services.AddControllers();
        builder.Services.AddSignalR().AddJsonProtocol();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();
        builder.Services.AddHttpClient();
        builder.Services.AddCors(options =>
        {
            options.AddPolicy("MedicBotPolicy", policyBuilder =>
            {
                policyBuilder.WithOrigins(Constants.WebUiOrigin).WithMethods("GET", "POST", "DELETE").WithHeaders("x-requested-with","x-signalr-user-agent").AllowCredentials()
                    // Browsers hide it from the page otherwise, and sent sounds would have no file type.
                    .WithExposedHeaders("Content-Disposition");
                
                if (builder.Environment.IsDevelopment())
                {
                    policyBuilder.WithOrigins(Constants.WebUiDevelopmentOrigin);
                }
            });
        });
        var webSocketOptions = new WebSocketOptions();
        webSocketOptions.AllowedOrigins.Add(Constants.WebUiOrigin);
        if (builder.Environment.IsDevelopment())
        {
            webSocketOptions.AllowedOrigins.Add(Constants.WebUiDevelopmentOrigin);
        }

        builder.Configuration.AddEnvironmentVariables("MedicBot_");
        WriteStartupDebug("Added prefixed environment variable source: MedicBot_");
        WriteStartupDebug("Config key presence: Discord:Token={DiscordToken}, Discord:OAuthClientId={DiscordClientId}, Discord:OAuthClientSecret={DiscordClientSecret}, Auth:JwtSecret={JwtSecret}, MongoDb:ConnectionString={MongoConnectionString}",
            HasConfiguredValue(builder.Configuration, "Discord:Token"),
            HasConfiguredValue(builder.Configuration, "Discord:OAuthClientId"),
            HasConfiguredValue(builder.Configuration, "Discord:OAuthClientSecret"),
            HasConfiguredValue(builder.Configuration, "Auth:JwtSecret"),
            HasConfiguredValue(builder.Configuration, "MongoDb:ConnectionString"));

        // Bind options from configuration (user secrets, environment variables, appsettings)
        builder.Services.Configure<DiscordOptions>(builder.Configuration.GetSection(DiscordOptions.SectionName));
        builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));
        builder.Services.Configure<ListeningOptions>(builder.Configuration.GetSection(ListeningOptions.SectionName));
        builder.Services.Configure<ShareLinkOptions>(builder.Configuration.GetSection(ShareLinkOptions.SectionName));
        builder.Services.Configure<UploadOptions>(builder.Configuration.GetSection(UploadOptions.SectionName));
        builder.Services.Configure<ChatOptions>(builder.Configuration.GetSection(ChatOptions.SectionName));

        var discordOptions = builder.Configuration.GetSection(DiscordOptions.SectionName).Get<DiscordOptions>();
        if (string.IsNullOrEmpty(discordOptions?.Token))
        {
            throw new InvalidOperationException("Discord bot token is not configured. Set 'Discord:Token' via user secrets or environment variables.");
        }
        if (string.IsNullOrEmpty(discordOptions.OAuthClientId) || string.IsNullOrEmpty(discordOptions.OAuthClientSecret))
        {
            throw new InvalidOperationException("Discord OAuth is not configured. Set 'Discord:OAuthClientId' and 'Discord:OAuthClientSecret' via user secrets or environment variables.");
        }

        var authOptions = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>();
        if (string.IsNullOrEmpty(authOptions?.JwtSecret))
        {
            throw new InvalidOperationException("JWT secret is not configured. Set 'Auth:JwtSecret' via user secrets or environment variables.");
        }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        });

        _ = DiscordAuthenticationDefaults.CallbackPath;
        builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            }).AddCookie(options =>
            {
                if (builder.Environment.IsDevelopment())
                {
                    options.LoginPath = "/Auth/LocalLogin";
                }
                else
                {
                    options.LoginPath = "/Auth/Login";
                }
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = (int) HttpStatusCode.Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = (int) HttpStatusCode.Forbidden;
                    return Task.CompletedTask;
                };
                options.Cookie.SameSite = SameSiteMode.None;
                // Both, because the browser forgets the cookie after one of them and the bot refuses it after the other.
                options.Cookie.MaxAge = Constants.LoginLifetime;
                options.ExpireTimeSpan = Constants.LoginLifetime;
                options.SlidingExpiration = true;
                options.Events.OnCheckSlidingExpiration = context =>
                {
                    // By default only in the second half of its life, and then again for as long as the old one. Logins
                    // from before this change were shorter, so give each one the full time.
                    if (context.ElapsedTime > TimeSpan.FromDays(1))
                    {
                        context.Properties.ExpiresUtc = context.Properties.IssuedUtc + Constants.LoginLifetime;
                        context.ShouldRenew = true;
                    }

                    return Task.CompletedTask;
                };
            })
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters {
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = false,
                    ValidateAudience = false,
                    IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(authOptions.JwtSecret)),
                    ClockSkew = TimeSpan.Zero
                };

                options.Events = new JwtBearerEvents {
                    OnMessageReceived = (context) => {
                        if (!context.Request.Query.TryGetValue("token", out StringValues values))
                        {
                            return Task.CompletedTask;
                        }

                        if (values.Count > 1) {
                            context.Response.StatusCode = (int) HttpStatusCode.BadRequest;
                            context.Fail(
                                "Only one 'token' query string parameter can be defined. " +
                                $"However, {values.Count:N0} were included in the request."
                            );

                            return Task.CompletedTask;
                        }

                        var token = values.Single();

                        if (string.IsNullOrWhiteSpace(token)) {
                            context.Response.StatusCode = (int) HttpStatusCode.Unauthorized;
                            context.Fail(
                                "The 'token' query string parameter was defined, " +
                                "but a value to represent the token was not included."
                            );

                            return Task.CompletedTask;
                        }

                        context.Token = token;

                        return Task.CompletedTask;
                    }
                };
            })
            .AddDiscord(options =>
            {
                options.ClientId = discordOptions.OAuthClientId;
                options.ClientSecret = discordOptions.OAuthClientSecret;
                options.CorrelationCookie.SameSite = SameSiteMode.None;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
            });

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("CombinedPolicy", policy =>
            {
                policy.AuthenticationSchemes.Add(JwtBearerDefaults.AuthenticationScheme);
                policy.AuthenticationSchemes.Add(CookieAuthenticationDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
                // A share link must not give access to the account of the person who shared it.
                policy.RequireAssertion(context => context.User.Identities.Any(i =>
                    i.IsAuthenticated && !i.HasClaim(c => c.Type == TokenManager.SharedAudioClaim)));
            });
            options.AddPolicy("SharedAudioPolicy", policy =>
            {
                policy.AuthenticationSchemes.Add(JwtBearerDefaults.AuthenticationScheme);
                policy.AuthenticationSchemes.Add(CookieAuthenticationDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => context.User.Identities.Any(i =>
                    i.IsAuthenticated && (i.FindFirst(TokenManager.SharedAudioClaim)?.Value is not { } sharedId ||
                                          sharedId == (context.Resource as HttpContext)?.GetRouteValue("audioId") as string)));
            });
        });

        // MongoDB
        var mongoDbSettings = builder.Configuration.GetSection("MongoDb").Get<MongoDbSettings>();
        if (mongoDbSettings?.ConnectionString is null)
        {
            throw new InvalidOperationException("MongoDB connection string is not configured. Set 'MongoDb:ConnectionString' via user secrets or environment variables.");
        }

        var mongoClientSettings = MongoClientSettings.FromConnectionString(mongoDbSettings.ConnectionString);
        var mongoClient = new MongoClient(mongoClientSettings);
        var mongoDb = mongoClient.GetDatabase(mongoDbSettings.Database)
            ?? throw new InvalidOperationException("Failed to connect to MongoDB database '" + mongoDbSettings.Database + "'.");

        builder.Services.AddSingleton<IMongoDatabase>(mongoDb);

        // Repositories
        builder.Services.AddSingleton<ISettingsRepository, SettingsRepository>();
        builder.Services.AddSingleton<IAudioRepository, AudioRepository>();
        builder.Services.AddSingleton<IAudioPlaybackLogRepository, AudioPlaybackLogRepository>();
        builder.Services.AddSingleton<IImageRepository, ImageRepository>();
        builder.Services.AddSingleton<IIntroRepository, IntroRepository>();
        builder.Services.AddSingleton<IListeningRepository, ListeningRepository>();
        builder.Services.AddSingleton<IRefreshTokenRepository, RefreshTokenRepository>();
        builder.Services.AddSingleton<IShareRepository, ShareRepository>();
        builder.Services.AddSingleton<IUserFavoritesRepository, UserFavoritesRepository>();
        builder.Services.AddSingleton<IUserMuteRepository, UserMuteRepository>();
        builder.Services.AddSingleton<IUserPointsRepository, UserPointsRepository>();
        builder.Services.AddSingleton<IChatSettingsRepository, ChatSettingsRepository>();

        // Event Handlers
        builder.Services.AddSingleton<IVoiceStateHandler, VoiceStateHandler>();
        builder.Services.AddSingleton<BotSettingHandler>();

        // Managers
        builder.Services.AddSingleton<ITokenManager, TokenManager>();
        builder.Services.AddSingleton<IUserManager, UserManager>();
        builder.Services.AddSingleton<IAudioManager, AudioManager>();
        builder.Services.AddSingleton<IImageManager, ImageManager>();
        builder.Services.AddSingleton<IImportExportManager, ImportExportManager>();
        builder.Services.AddSingleton<IMiscManager, MiscManager>();
        builder.Services.AddSingleton<ISoundFileManager, SoundFileManager>();
        builder.Services.AddSingleton<IShareManager, ShareManager>();
        builder.Services.AddSingleton<IProfileManager, ProfileManager>();

        // Chat: dictionaries, iftar times and triggers
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddHttpClient(ChatWebClient.HttpClientName, ChatWebClient.Configure);
        builder.Services.AddSingleton<ChatWebClient>();
        builder.Services.AddSingleton<DictionaryService>();
        builder.Services.AddSingleton<PrayerTimes>();
        builder.Services.AddSingleton<IftarService>();
        builder.Services.AddSingleton<TriggerService>();

        #region Logger Config

        // Configured before the host is built, so DSharpPlus (resolved from DI) can log through it from the start.
        var loggerConfiguration = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console(
                outputTemplate: Constants.SerilogOutputTemplate);

        var mongoDbConnectionStringWithDatabaseName = mongoDbSettings.GetConnectionStringWithDatabaseName();
        if (mongoDbConnectionStringWithDatabaseName != null)
        {
            loggerConfiguration.WriteTo.MongoDBBson(mongoDbConnectionStringWithDatabaseName,
                cappedMaxDocuments: 10000,
                rollingInterval: Serilog.Sinks.MongoDB.RollingInterval.Month);
        }

        if (builder.Environment.IsDevelopment())
        {
            loggerConfiguration.MinimumLevel.Debug();
        }

        Log.Logger = loggerConfiguration.CreateLogger();

        // Same split as before the v5 migration: DSharpPlus logs go to Serilog (console template + MongoDB), everything
        // else (ASP.NET Core, Lavalink4NET) stays on the default console provider.
        builder.Logging.AddSerilog(dispose: false);
        builder.Logging.AddFilter<SerilogLoggerProvider>(null, LogLevel.None);
        builder.Logging.AddFilter<SerilogLoggerProvider>("DSharpPlus", LogLevel.Trace);
        builder.Logging.AddFilter<ConsoleLoggerProvider>("DSharpPlus", LogLevel.None);

        #endregion

        #region Discord Client Config

        // DSharpPlus v5 lives in the app's DI container. DiscordBotService connects and disconnects the client together
        // with the host, so there is no static client and no manual cleanup any more.
        builder.Services.AddDiscordClient(discordOptions.Token, DiscordIntents.All);
        builder.Services.AddCommandsNextExtension(commands =>
        {
            commands.RegisterCommands<BaseCommands>();
            commands.RegisterCommands<AudioCommands>();
            commands.RegisterCommands<ImageCommands>();
            commands.RegisterCommands<SettingsCommands>();
            commands.RegisterCommands<ImportExportCommands>();
            commands.RegisterCommands<MiscCommands>();
            commands.RegisterCommands<ListenCommands>();
            commands.RegisterCommands<DictionaryCommands>();
            commands.RegisterCommands<IftarCommands>();
            commands.RegisterCommands<TriggerCommands>();
            commands.RegisterCommands<EffectCommands>();
            commands.RegisterCommands<IntroCommands>();
            commands.RegisterConverter(new StringLowercaseConverter());
            commands.CommandErrored += LogCommandErrorAsync;
        }, new CommandsNextConfiguration
        {
            StringPrefixes = Constants.BotPrefixes,
            CommandExecutor = new TaskCommandExecutor()
        });
        builder.Services.AddInteractivityExtension(new InteractivityConfiguration
        {
            PollBehaviour = PollBehaviour.KeepEmojis,
            Timeout = TimeSpan.FromSeconds(15)
        });
        builder.Services.ConfigureEventHandlers(events => events.AddEventHandlers<DiscordEventHandler>());
        builder.Services.ConfigureEventHandlers(events => events.AddEventHandlers<ChatMessageHandler>());
        builder.Services.ConfigureEventHandlers(events => events.AddEventHandlers<IntroHandler>(ServiceLifetime.Singleton));
        builder.Services.ConfigureEventHandlers(events => events.AddEventHandlers<GuildOutageHandler>());

        // Registered before AddLavalink, as in Lavalink4NET's own sample, so the client starts first.
        builder.Services.AddHostedService<DiscordBotService>();

        #endregion

        #region Lavalink Config

        // Lavalink4NET.DSharpPlus.Nightly: same AddLavalink() call; it also registers its own hosted service.
        builder.Services.AddLavalink();
        builder.Services.ConfigureLavalink(config =>
        {
            config.Passphrase = Constants.LavalinkPassword;
            config.BaseAddress = new Uri(Constants.LavalinkHttp);
            config.WebSocketUri = new Uri(Constants.LavalinkWebSocket);
        });

        // After Lavalink, so it stops before it.
        builder.Services.AddSingleton<VoiceTriggerService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<VoiceTriggerService>());
        builder.Services.AddHostedService<AloneWatcher>();

        #endregion

        var app = builder.Build();

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseForwardedHeaders();

        app.UseHttpsRedirection();

        app.UseCors("MedicBotPolicy");

        app.UseWebSockets(webSocketOptions);

        app.UseCookiePolicy(new CookiePolicyOptions
        {
            MinimumSameSitePolicy = SameSiteMode.None,
            Secure = CookieSecurePolicy.Always
        });

        app.UseAuthentication();

        app.UseAuthorization();

        app.MapControllers();

        app.MapHub<PlaybackHub>("/PlaybackHub");

        #endregion

        #region Initializations

        // Ensure tracks folder exists
        Log.Information("Checking initial directories");
        var audioTracksPath = Constants.AudioTracksPath;
        var imagesPath = Constants.ImagesPath;
        var tempFilesPath = Constants.TempFilesPath;
        if (!Directory.Exists(audioTracksPath))
        {
            Log.Information("Creating {DirectoryPath}", audioTracksPath);
            Directory.CreateDirectory(audioTracksPath);
        }

        if (!Directory.Exists(imagesPath))
        {
            Log.Information("Creating {DirectoryPath}", imagesPath);
            Directory.CreateDirectory(imagesPath);
        }

        if (!Directory.Exists(tempFilesPath))
        {
            Log.Information("Creating {DirectoryPath}", tempFilesPath);
            Directory.CreateDirectory(tempFilesPath);
        }

        #endregion

        // Starts the web app plus the hosted services (Discord client, Lavalink) and runs until shutdown, which
        // disconnects the client through DiscordBotService.StopAsync.
        var stopping = app.Lifetime.ApplicationStopping;
        try
        {
            await app.RunAsync();
        }
        catch (Exception e) when (stopping.IsCancellationRequested &&
                                  e is OperationCanceledException or AggregateException)
        {
            // Lavalink4NET throws this on shutdown when it never reached Lavalink. It is still a normal shutdown.
            Log.Warning(e, "A service did not stop cleanly");
        }
    }

    // CommandsNext swallows exceptions that a command doesn't catch; log them so failures are visible.
    private static Task LogCommandErrorAsync(CommandsNextExtension sender, CommandErrorEventArgs e)
    {
        if (e.Exception is CommandNotFoundException or ChecksFailedException)
        {
            return Task.CompletedTask;
        }

        Log.Warning(e.Exception, "Command {Command} failed for {User} with input {Input}",
            e.Command?.QualifiedName, e.Context.User, e.Context.Message.Content);
        return Task.CompletedTask;
    }

    private static bool HasConfiguredValue(IConfiguration configuration, string key)
    {
        return !string.IsNullOrWhiteSpace(configuration[key]);
    }

    private static string GetNonEmptyEnvironmentVariable(string variableName)
    {
        var value = Environment.GetEnvironmentVariable(variableName);
        return string.IsNullOrWhiteSpace(value) ? "<not set>" : value;
    }

    private static void WriteStartupDebug(string messageTemplate, params object?[] propertyValues)
    {
        var renderedMessage = messageTemplate;
        foreach (var propertyValue in propertyValues)
        {
            var placeholderStart = renderedMessage.IndexOf('{');
            var placeholderEnd = renderedMessage.IndexOf('}', placeholderStart + 1);
            if (placeholderStart < 0 || placeholderEnd < 0)
            {
                break;
            }

            renderedMessage = renderedMessage.Remove(placeholderStart, placeholderEnd - placeholderStart + 1)
                .Insert(placeholderStart, propertyValue?.ToString() ?? "<null>");
        }

        Console.WriteLine($"[startup-debug] {renderedMessage}");
    }
}