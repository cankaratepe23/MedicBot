using System.Diagnostics;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MedicBot.Harness;

/// <summary>A local MongoDB with Atlas Search in Docker. Each run uses its own, new database in it.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private const string Image = "mongodb/mongodb-atlas-local:8.0.28";
    private const string Container = "medicbot-harness-db";

    private readonly MongoClient _client;
    private readonly bool _keep;

    private TestDatabase(MongoClient client, string connectionString, string name, bool keep)
    {
        _client = client;
        _keep = keep;
        ConnectionString = connectionString;
        Name = name;
        Db = client.GetDatabase(name);
    }

    public string ConnectionString { get; }
    public string Name { get; }
    public IMongoDatabase Db { get; }

    public IMongoCollection<BsonDocument> Tracks => Db.GetCollection<BsonDocument>("audioTracks");
    public IMongoCollection<BsonDocument> Images => Db.GetCollection<BsonDocument>("reactionImages");
    public IMongoCollection<BsonDocument> Settings => Db.GetCollection<BsonDocument>("botSettings");
    public IMongoCollection<BsonDocument> Points => Db.GetCollection<BsonDocument>("userPoints");
    public IMongoCollection<BsonDocument> Mutes => Db.GetCollection<BsonDocument>("userMutes");
    public IMongoCollection<BsonDocument> Shares => Db.GetCollection<BsonDocument>("shares");
    public IMongoCollection<BsonDocument> PlaybackLogs => Db.GetCollection<BsonDocument>("audioPlaybackLogs");

    public static async Task<TestDatabase> StartAsync(bool keep)
    {
        if (await DockerAsync("image", "inspect", Image) is null)
        {
            throw new InvalidOperationException($"The test database image is missing. Run: docker pull {Image}");
        }

        var started = false;
        if (await DockerAsync("port", Container, "27017/tcp") is null)
        {
            // Without -f: this only removes a stopped container, never one that a parallel run has just started.
            await DockerAsync("rm", Container);
            started = await DockerAsync("run", "-d", "--rm", "--name", Container, "-p", "127.0.0.1::27017", Image) is not null;
        }

        // If starting it failed, a parallel run was probably faster, and its container is ready in a moment.
        string? port = null;
        for (var attempt = 0; attempt < 20 && string.IsNullOrWhiteSpace(port); attempt++)
        {
            port = await DockerAsync("port", Container, "27017/tcp");
            await Task.Delay(string.IsNullOrWhiteSpace(port) ? 500 : 0);
        }

        var address = port?.Split('\n')[0].Trim()
                      ?? throw new InvalidOperationException("Docker could not start the test database. Is Docker Desktop running?");
        var connectionString = $"mongodb://{address}/?directConnection=true";
        var settings = MongoClientSettings.FromConnectionString(connectionString);
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(3);
        var database = new TestDatabase(new MongoClient(settings), connectionString, $"harness_{Guid.NewGuid():N}"[..20], keep || !started);
        await database.CreateSearchIndexesAsync();
        return database;
    }

    private async Task CreateSearchIndexesAsync()
    {
        // The image starts MongoDB first and the search service a little later, so retry until both accept work.
        await Wait.UntilAsync("the test database to accept search indexes", TimeSpan.FromSeconds(90), async () =>
        {
            try
            {
                foreach (var (collection, fields) in new[] { (Tracks, new[] { "Name", "Aliases" }), (Images, ["Name"]) })
                {
                    if ((await (await collection.SearchIndexes.ListAsync()).ToListAsync()).Count == 0)
                    {
                        await Db.CreateCollectionAsync(collection.CollectionNamespace.CollectionName);
                        await collection.SearchIndexes.CreateOneAsync(SearchIndex(fields), "default");
                    }
                }

                return true;
            }
            catch (MongoCommandException e) when (e.Code == 48)
            {
                return false; // The collection exists from an earlier attempt; the next one creates its index.
            }
            catch (Exception e) when (e is MongoException or TimeoutException)
            {
                return false;
            }
        });
    }

    private static BsonDocument SearchIndex(string[] fields)
    {
        return new BsonDocument("mappings", new BsonDocument
        {
            { "dynamic", false },
            {
                "fields", new BsonDocument(fields.Select(f => new BsonElement(f, new BsonArray
                {
                    new BsonDocument("type", "autocomplete"), new BsonDocument("type", "string")
                })))
            }
        });
    }

    /// <summary>Waits until the search service has indexed a document, which happens shortly after the write.</summary>
    public static Task UntilSearchableAsync(IMongoCollection<BsonDocument> collection, string name)
    {
        var search = new BsonDocument("$search", new BsonDocument("text", new BsonDocument { { "query", name }, { "path", "Name" } }));
        return Wait.UntilAsync($"'{name}' to be searchable", TimeSpan.FromSeconds(60), async () =>
        {
            try
            {
                var found = await collection.Aggregate<BsonDocument>(new[] { search, new BsonDocument("$match", new BsonDocument("Name", name)) }).ToListAsync();
                return found.Count > 0;
            }
            catch (MongoException)
            {
                return false; // The search service is still starting.
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _client.DropDatabaseAsync(Name);
        }
        finally
        {
            if (!_keep)
            {
                await DockerAsync("rm", "-f", Container);
            }
        }
    }

    private static async Task<string?> DockerAsync(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("docker", arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0 ? (await output).Trim() : null;
    }
}
