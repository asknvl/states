using MongoDB.Driver;
using states.Mongo.Documents.Outbox;

namespace states.Mongo.Repositories;

public class OutboxRepository : IOutboxRepository
{
    private readonly IMongoCollection<OutboxDocument> collection;

    public OutboxRepository(MongoContext context)
    {
        collection = context.Outbox;
    }

    public async Task<bool> TryAdd(OutboxDocument document, CancellationToken ct)
    {
        try
        {
            await collection.InsertOneAsync(document, cancellationToken: ct);
            return true;
        }
        catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public Task<OutboxDocument?> TakeNext(TimeSpan claimTimeout, CancellationToken ct)
    {
        var staleThreshold = DateTime.UtcNow - claimTimeout;

        var filter = Builders<OutboxDocument>.Filter.Or(
            Builders<OutboxDocument>.Filter.Eq(x => x.ClaimedAt, null),
            Builders<OutboxDocument>.Filter.Lt(x => x.ClaimedAt, staleThreshold));

        var update = Builders<OutboxDocument>.Update.Set(x => x.ClaimedAt, DateTime.UtcNow);

        var options = new FindOneAndUpdateOptions<OutboxDocument>
        {
            ReturnDocument = ReturnDocument.After,
            Sort = Builders<OutboxDocument>.Sort.Ascending(x => x.CreatedAt)
        };

        return collection.FindOneAndUpdateAsync(filter, update, options, ct)!;
    }

    public async Task<bool> HasOlderLeadState(Guid chatId, long version, CancellationToken ct)
    {
        var older = await collection
            .Find(x => x.ChatId == chatId && x.Version < version)
            .ToListAsync(ct);

        // Конверсии идут в другой топик (и Version у них всегда 0) — порядок lead-событий они
        // не держат. Тип смотрим у материализованного документа, а не фильтром по _t: у одного
        // чата в очереди единицы документов.
        return older.Any(d => d is LeadStateOutboxDocument);
    }

    // Отдельного поля «не раньше» нет: документ считается свободным, когда его claimedAt
    // старше claimTimeout, — сдвигаем claimedAt в прошлое так, чтобы это наступило через delay.
    public async Task Defer(Guid id, TimeSpan claimTimeout, TimeSpan delay, CancellationToken ct)
    {
        if (delay > claimTimeout)
            delay = claimTimeout;

        var claimedAt = DateTime.UtcNow - claimTimeout + delay;

        await collection.UpdateOneAsync(
            x => x.Id == id,
            Builders<OutboxDocument>.Update.Set(x => x.ClaimedAt, claimedAt),
            cancellationToken: ct);
    }

    public async Task Delete(Guid id, CancellationToken ct)
    {
        await collection.DeleteOneAsync(x => x.Id == id, ct);
    }

    public async Task<DateTime?> GetOldestCreatedAt(CancellationToken ct)
    {
        var oldest = await collection
            .Find(FilterDefinition<OutboxDocument>.Empty)
            .SortBy(x => x.CreatedAt)
            .Limit(1)
            .Project(x => x.CreatedAt)
            .ToListAsync(ct);

        return oldest.Count > 0 ? oldest[0] : null;
    }
}
