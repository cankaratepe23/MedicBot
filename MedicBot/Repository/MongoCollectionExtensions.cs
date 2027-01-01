using MongoDB.Driver;
using Serilog;

namespace MedicBot.Repository;

public static class MongoCollectionExtensions
{
    /// <summary>
    ///     Does nothing if the index exists. In the background, because the bot works without it too, and the first time
    ///     can take a while on a large collection.
    /// </summary>
    public static void CreateIndexInBackground<T>(this IMongoCollection<T> collection, IndexKeysDefinition<T> keys, CreateIndexOptions? options = null)
    {
        _ = CreateAsync();

        async Task CreateAsync()
        {
            try
            {
                await collection.Indexes.CreateOneAsync(new CreateIndexModel<T>(keys, options));
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not create an index on {Collection}", collection.CollectionNamespace.CollectionName);
            }
        }
    }
}
