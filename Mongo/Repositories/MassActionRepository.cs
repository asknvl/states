using MongoDB.Driver;
using states.Mongo.Documents.MassActions;

namespace states.Mongo.Repositories;

public class MassActionRepository : IMassActionRepository
{
    private readonly IMongoCollection<MassActionJobDocument> jobs;
    private readonly IMongoCollection<MassActionTargetDocument> targets;

    public MassActionRepository(MongoContext context)
    {
        jobs = context.MassActionJobs;
        targets = context.MassActionTargets;
    }

    #region jobs
    public async Task<bool> TryInsertJob(MassActionJobDocument job, CancellationToken ct)
    {
        try
        {
            await jobs.InsertOneAsync(job, cancellationToken: ct);
            return true;
        }
        catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public Task<MassActionJobDocument?> GetJob(Guid tenantId, Guid jobId, CancellationToken ct)
        => jobs.Find(x => x.TenantId == tenantId && x.Id == jobId).FirstOrDefaultAsync(ct)!;

    public Task<MassActionJobDocument?> GetJob(Guid jobId, CancellationToken ct)
        => jobs.Find(x => x.Id == jobId).FirstOrDefaultAsync(ct)!;

    public Task<MassActionJobDocument?> GetJobByIdempotencyKey(Guid tenantId, string idempotencyKey, CancellationToken ct)
        => jobs.Find(x => x.TenantId == tenantId && x.IdempotencyKey == idempotencyKey).FirstOrDefaultAsync(ct)!;

    public async Task<List<MassActionJobDocument>> SearchJobs(
        Guid tenantId,
        List<Guid>? spaceIds,
        List<Guid>? botIds,
        List<MassActionJobStatus>? statuses,
        Guid? cursorId,
        int limit,
        CancellationToken ct)
    {
        var filter = Builders<MassActionJobDocument>.Filter.Eq(x => x.TenantId, tenantId);

        // spaceIds — скоуп доступа вызывающего (как у GET /tags, /funnels): пустой = весь тенант
        if (spaceIds is { Count: > 0 })
            filter &= Builders<MassActionJobDocument>.Filter.In(x => x.SpaceId, spaceIds);

        if (botIds is { Count: > 0 })
            filter &= Builders<MassActionJobDocument>.Filter.Or(
                Builders<MassActionJobDocument>.Filter.AnyIn(x => x.BotIds, botIds),
                Builders<MassActionJobDocument>.Filter.Size(x => x.BotIds, 0));

        if (statuses is { Count: > 0 })
            filter &= Builders<MassActionJobDocument>.Filter.In(x => x.Status, statuses);

        // Курсор от новых к старым: Id — Guid v7, растёт со временем
        if (cursorId.HasValue)
            filter &= Builders<MassActionJobDocument>.Filter.Lt(x => x.Id, cursorId.Value);

        return await jobs.Find(filter)
            .SortByDescending(x => x.Id)
            .Limit(limit)
            .ToListAsync(ct);
    }

    public async Task<bool> HasActiveJob(Guid tenantId, Guid spaceId, CancellationToken ct)
    {
        var count = await jobs.CountDocumentsAsync(
            x => x.TenantId == tenantId && x.SpaceId == spaceId && x.Status == MassActionJobStatus.InProgress,
            new CountOptions { Limit = 1 },
            ct);

        return count > 0;
    }

    public Task<List<MassActionJobDocument>> GetActiveJobs(CancellationToken ct)
        => jobs.Find(x => x.Status == MassActionJobStatus.InProgress)
            .SortBy(x => x.CreatedAt)
            .ToListAsync(ct);

    public Task<List<MassActionJobDocument>> GetCancelledUnpurgedJobs(CancellationToken ct)
        => jobs.Find(x => x.Status == MassActionJobStatus.Cancelled && !x.TargetsPurged)
            .ToListAsync(ct);

    public Task<MassActionJobDocument?> TryTransitionJob(
        Guid tenantId,
        Guid jobId,
        MassActionJobStatus[] from,
        MassActionJobStatus to,
        CancellationToken ct)
    {
        var filter = Builders<MassActionJobDocument>.Filter.Eq(x => x.TenantId, tenantId)
            & Builders<MassActionJobDocument>.Filter.Eq(x => x.Id, jobId)
            & Builders<MassActionJobDocument>.Filter.In(x => x.Status, from);

        var update = Builders<MassActionJobDocument>.Update.Set(x => x.Status, to);

        return jobs.FindOneAndUpdateAsync(
            filter, update,
            new FindOneAndUpdateOptions<MassActionJobDocument> { ReturnDocument = ReturnDocument.After },
            ct)!;
    }

    public async Task<bool> TryCompleteJob(Guid jobId, MassActionProgress exactProgress, CancellationToken ct)
    {
        var filter = Builders<MassActionJobDocument>.Filter.Eq(x => x.Id, jobId)
            & Builders<MassActionJobDocument>.Filter.Eq(x => x.Status, MassActionJobStatus.InProgress);

        var update = Builders<MassActionJobDocument>.Update
            .Set(x => x.Status, MassActionJobStatus.Completed)
            .Set(x => x.Progress, exactProgress)
            .Set(x => x.CompletedAt, DateTime.UtcNow)
            .Unset(x => x.WaitingReason);

        var result = await jobs.UpdateOneAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount == 1;
    }

    public Task IncProgress(Guid jobId, MassActionTargetStatus outcome, CancellationToken ct)
    {
        var update = outcome switch
        {
            MassActionTargetStatus.Succeeded => Builders<MassActionJobDocument>.Update.Inc(x => x.Progress.Succeeded, 1),
            MassActionTargetStatus.Unchanged => Builders<MassActionJobDocument>.Update.Inc(x => x.Progress.Unchanged, 1),
            MassActionTargetStatus.Skipped => Builders<MassActionJobDocument>.Update.Inc(x => x.Progress.Skipped, 1),
            MassActionTargetStatus.Failed => Builders<MassActionJobDocument>.Update.Inc(x => x.Progress.Failed, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Not a terminal target status")
        };

        return jobs.UpdateOneAsync(x => x.Id == jobId, update, cancellationToken: ct);
    }

    public async Task<MassActionProgress> RecountProgress(Guid jobId, int total, CancellationToken ct)
    {
        var counts = await targets.Aggregate()
            .Match(x => x.JobId == jobId)
            .Group(x => x.Status, g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var byStatus = counts.ToDictionary(x => x.Status, x => x.Count);

        return new MassActionProgress
        {
            Total = total,
            Succeeded = byStatus.GetValueOrDefault(MassActionTargetStatus.Succeeded),
            Unchanged = byStatus.GetValueOrDefault(MassActionTargetStatus.Unchanged),
            Skipped = byStatus.GetValueOrDefault(MassActionTargetStatus.Skipped),
            Failed = byStatus.GetValueOrDefault(MassActionTargetStatus.Failed)
        };
    }

    public Task SetProgress(Guid jobId, MassActionProgress progress, CancellationToken ct)
        => jobs.UpdateOneAsync(
            x => x.Id == jobId,
            Builders<MassActionJobDocument>.Update.Set(x => x.Progress, progress),
            cancellationToken: ct);

    public Task SetWaitingReason(Guid jobId, string? reason, CancellationToken ct)
    {
        var update = reason is null
            ? Builders<MassActionJobDocument>.Update.Unset(x => x.WaitingReason)
            : Builders<MassActionJobDocument>.Update.Set(x => x.WaitingReason, reason);

        return jobs.UpdateOneAsync(x => x.Id == jobId, update, cancellationToken: ct);
    }

    public Task MarkTargetsPurged(Guid jobId, CancellationToken ct)
        => jobs.UpdateOneAsync(
            x => x.Id == jobId,
            Builders<MassActionJobDocument>.Update.Set(x => x.TargetsPurged, true),
            cancellationToken: ct);
    #endregion

    #region targets
    public async Task InsertTargets(List<MassActionTargetDocument> list, CancellationToken ct)
    {
        if (list.Count == 0)
            return;

        try
        {
            // ordered:false — дубликаты по unique (jobId, chatId) пропускаются, остальные
            // документы пачки вставляются: повтор той же пачки после обрыва идемпотентен
            await targets.InsertManyAsync(list, new InsertManyOptions { IsOrdered = false }, ct);
        }
        catch (MongoBulkWriteException<MassActionTargetDocument> e)
            when (e.WriteErrors.All(w => w.Category == ServerErrorCategory.DuplicateKey))
        {
        }
    }

    public Task<MassActionTargetDocument?> ClaimNextTarget(Guid jobId, CancellationToken ct)
    {
        var filter = Builders<MassActionTargetDocument>.Filter.Eq(x => x.JobId, jobId)
            & Builders<MassActionTargetDocument>.Filter.Eq(x => x.Status, MassActionTargetStatus.Pending);

        var update = Builders<MassActionTargetDocument>.Update
            .Set(x => x.Status, MassActionTargetStatus.InProgress)
            .Set(x => x.ClaimedAt, DateTime.UtcNow);

        var options = new FindOneAndUpdateOptions<MassActionTargetDocument>
        {
            ReturnDocument = ReturnDocument.After,
            Sort = Builders<MassActionTargetDocument>.Sort.Ascending(x => x.Id)
        };

        return targets.FindOneAndUpdateAsync(filter, update, options, ct)!;
    }

    public async Task<bool> FinishTarget(Guid targetId, MassActionTargetStatus outcome, string? error, CancellationToken ct)
    {
        var filter = Builders<MassActionTargetDocument>.Filter.Eq(x => x.Id, targetId)
            & Builders<MassActionTargetDocument>.Filter.Eq(x => x.Status, MassActionTargetStatus.InProgress);

        var update = Builders<MassActionTargetDocument>.Update
            .Set(x => x.Status, outcome)
            .Set(x => x.ProcessedAt, DateTime.UtcNow);

        update = error is null
            ? update.Unset(x => x.Error)
            : update.Set(x => x.Error, error);

        var result = await targets.UpdateOneAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount == 1;
    }

    public Task<long> CountTargets(Guid jobId, MassActionTargetStatus status, CancellationToken ct)
        => targets.CountDocumentsAsync(x => x.JobId == jobId && x.Status == status, cancellationToken: ct);

    public async Task<long> ReclaimStuckTargets(TimeSpan claimTimeout, CancellationToken ct)
    {
        var staleThreshold = DateTime.UtcNow - claimTimeout;

        var filter = Builders<MassActionTargetDocument>.Filter.Eq(x => x.Status, MassActionTargetStatus.InProgress)
            & Builders<MassActionTargetDocument>.Filter.Lt(x => x.ClaimedAt, staleThreshold);

        var update = Builders<MassActionTargetDocument>.Update
            .Set(x => x.Status, MassActionTargetStatus.Pending)
            .Unset(x => x.ClaimedAt);

        var result = await targets.UpdateManyAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount;
    }

    public async Task<long> RetryFailedTargets(Guid jobId, CancellationToken ct)
    {
        var filter = Builders<MassActionTargetDocument>.Filter.Eq(x => x.JobId, jobId)
            & Builders<MassActionTargetDocument>.Filter.Eq(x => x.Status, MassActionTargetStatus.Failed);

        var update = Builders<MassActionTargetDocument>.Update
            .Set(x => x.Status, MassActionTargetStatus.Pending)
            .Unset(x => x.ClaimedAt)
            .Unset(x => x.ProcessedAt)
            .Unset(x => x.Error);

        var result = await targets.UpdateManyAsync(filter, update, cancellationToken: ct);
        return result.ModifiedCount;
    }

    public Task DeleteTargets(Guid jobId, CancellationToken ct)
        => targets.DeleteManyAsync(x => x.JobId == jobId, ct);

    public async Task<List<MassActionTargetDocument>> SearchTargets(
        Guid tenantId,
        Guid jobId,
        List<MassActionTargetStatus>? statuses,
        Guid? cursorId,
        int limit,
        CancellationToken ct)
    {
        var filter = Builders<MassActionTargetDocument>.Filter.Eq(x => x.TenantId, tenantId)
            & Builders<MassActionTargetDocument>.Filter.Eq(x => x.JobId, jobId);

        if (statuses is { Count: > 0 })
            filter &= Builders<MassActionTargetDocument>.Filter.In(x => x.Status, statuses);

        if (cursorId.HasValue)
            filter &= Builders<MassActionTargetDocument>.Filter.Gt(x => x.Id, cursorId.Value);

        return await targets.Find(filter)
            .SortBy(x => x.Id)
            .Limit(limit)
            .ToListAsync(ct);
    }
    #endregion
}
