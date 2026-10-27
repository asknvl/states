using System.Text.Json;
using states.Dtos.MassActions;
using states.Exceptions.MassActions;
using states.Mongo.Documents;
using states.Mongo.Documents.MassActions;
using states.Mongo.Repositories;
using states.Services.CampaignService;
using states.Services.FunnelService.Runtime;
using states.Services.LeadService;
using states.Services.TgEngineService;
using states.Services.TGEngineClient.Dtos;

namespace states.Services.MassActions.Application;

public class MassActionApplicationService : IMassActionApplicationService
{
    // Статусы, которые можно ставить массово: Manual — «отдать оператору», Finished —
    // «завершить воронку», Waiting/Nothing — вернуть лида в автоматику (типовой кейс:
    // снять Error пачке лидов, не перезапуская ноду). Blocked/Error ставит только система.
    private static readonly LeadFunnelStatus[] AllowedStatuses =
    [
        LeadFunnelStatus.Manual,
        LeadFunnelStatus.Finished,
        LeadFunnelStatus.Waiting,
        LeadFunnelStatus.Nothing
    ];

    private readonly IMassActionRepository massActionRepository;
    private readonly ITGEngineClient tgEngineClient;
    private readonly ICampaignClient campaignClient;
    private readonly IFunnelRuntimeCache funnelCache;
    private readonly ITenantTagsRepository tenantTagsRepository;
    private readonly ILogger<MassActionApplicationService> logger;

    public MassActionApplicationService(
        IMassActionRepository massActionRepository,
        ITGEngineClient tgEngineClient,
        ICampaignClient campaignClient,
        IFunnelRuntimeCache funnelCache,
        ITenantTagsRepository tenantTagsRepository,
        ILogger<MassActionApplicationService> logger)
    {
        this.massActionRepository = massActionRepository;
        this.tgEngineClient = tgEngineClient;
        this.campaignClient = campaignClient;
        this.funnelCache = funnelCache;
        this.tenantTagsRepository = tenantTagsRepository;
        this.logger = logger;
    }

    #region public
    public async Task<MassActionJobDto> CreateJob(CreateMassActionJobDto dto, CancellationToken ct)
    {
        ValidateCreateRequest(dto);

        // Повторный запрос с тем же ключом (ретрай клиента после обрыва) — задание уже создано
        if (!string.IsNullOrWhiteSpace(dto.IdempotencyKey))
        {
            var existing = await massActionRepository.GetJobByIdempotencyKey(dto.TenantId, dto.IdempotencyKey, ct);
            if (existing != null)
                return ToDto(existing);
        }

        // Один запущенный джоб на спейс. Check-then-act без замка: конкурентная пара запросов
        // может проскочить оба — это продуктовое ограничение темпа, не инвариант корректности,
        // общую нагрузку держат MaxParallelJobs воркера и backpressure по outbox.
        if (await massActionRepository.HasActiveJob(dto.TenantId, dto.SpaceId, ct))
            throw new MassActionConflictException(
                $"Space {dto.SpaceId} already has a mass action job in progress");

        var addTags = await ResolveAddTags(dto.TenantId, dto.Changes.AddTagIds);
        var bindCampaign = await ResolveBindCampaign(dto, ct);

        var resolved = await tgEngineClient.ResolveChatIds(
            new ResolveChatIdsRequestDto(
                dto.TenantId,
                SpaceIds: [dto.SpaceId],
                BotIds: dto.BotIds is { Count: > 0 } ? dto.BotIds : null,
                dto.SelectAll,
                IncludeChatIds: dto.IncludeChatIds?.Distinct().ToList(),
                ExcludeChatIds: dto.ExcludeChatIds?.Distinct().ToList(),
                dto.DefaultFilter,
                dto.SmartFilter),
            ct);

        if (resolved.ChatIds.Count == 0)
            throw new MassActionValidationException("No chats matched the selection");

        var now = DateTime.UtcNow;
        var jobId = Guid.CreateVersion7();

        var targets = resolved.ChatIds
            .Select(chatId => new MassActionTargetDocument
            {
                Id = Guid.CreateVersion7(),
                TenantId = dto.TenantId,
                JobId = jobId,
                ChatId = chatId,
                Status = MassActionTargetStatus.Pending,
                CreatedAt = now
            })
            .ToList();

        var job = new MassActionJobDocument
        {
            Id = jobId,
            TenantId = dto.TenantId,
            SpaceId = dto.SpaceId,
            BotIds = dto.BotIds?.Distinct().ToList() ?? [],
            Name = dto.Name.Trim(),
            AuthorId = dto.AuthorId,
            AuthorName = dto.AuthorName,
            Changes = ToDocument(dto.Changes, addTags, bindCampaign),
            Status = MassActionJobStatus.InProgress,
            Progress = new MassActionProgress { Total = targets.Count },
            Filter = SerializeFilter(dto),
            IdempotencyKey = string.IsNullOrWhiteSpace(dto.IdempotencyKey) ? null : dto.IdempotencyKey,
            CreatedAt = now
        };

        // Сначала цели, потом задание — оно и есть точка коммита (как в масс-пуше): упало
        // до вставки задания — запрос вернул ошибку, осиротевшие цели воркеру не видны
        // (он идёт от заданий) и уходят по TTL.
        await massActionRepository.InsertTargets(targets, ct);

        if (!await massActionRepository.TryInsertJob(job, ct))
        {
            // Конкурентный дабл-сабмит с тем же ключом: первый уже вставил задание
            var existing = await massActionRepository.GetJobByIdempotencyKey(dto.TenantId, dto.IdempotencyKey!, ct)
                ?? throw new MassActionConflictException("Duplicate idempotency key");

            return ToDto(existing);
        }

        logger.LogInformation(
            "MassAction job created JobId={JobId} TenantId={TenantId} SpaceId={SpaceId} Targets={Targets} Move={Move} Status={Status} RemoveTags={RemoveTags} AddTags={AddTags} MarkRead={MarkRead}",
            job.Id, job.TenantId, job.SpaceId, targets.Count,
            job.Changes.Move?.GetType().Name, job.Changes.Status,
            job.Changes.RemoveTagIds.Count, job.Changes.AddTags.Count, job.Changes.MarkRead);

        return ToDto(job);
    }

    public async Task<MassActionJobDto> GetJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct)
        => ToDto(await GetScopedJob(tenantId, spaceId, jobId, ct));

    public async Task<MassActionJobDto> PauseJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct)
    {
        var job = await GetScopedJob(tenantId, spaceId, jobId, ct);

        var paused = await massActionRepository.TryTransitionJob(
            tenantId, jobId, [MassActionJobStatus.InProgress], MassActionJobStatus.Paused, ct)
            ?? throw new MassActionValidationException($"MassAction job in status {job.Status} cannot be paused");

        logger.LogInformation("MassAction job paused JobId={JobId} TenantId={TenantId}", jobId, tenantId);

        return ToDto(paused);
    }

    public async Task<MassActionJobDto> ResumeJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct)
    {
        var job = await GetScopedJob(tenantId, spaceId, jobId, ct);

        var resumed = await massActionRepository.TryTransitionJob(
            tenantId, jobId, [MassActionJobStatus.Paused], MassActionJobStatus.InProgress, ct)
            ?? throw new MassActionValidationException($"MassAction job in status {job.Status} cannot be resumed");

        logger.LogInformation("MassAction job resumed JobId={JobId} TenantId={TenantId}", jobId, tenantId);

        return ToDto(resumed);
    }

    public async Task<MassActionJobDto> CancelJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct)
    {
        var job = await GetScopedJob(tenantId, spaceId, jobId, ct);

        // Сначала статус (воркер перестаёт клеймить цели за одну итерацию), потом удаление
        // целей. Упали между — воркер докатит удаление по флагу targetsPurged=false.
        // Уже применённые изменения не откатываются; цель «в полёте» применится, но
        // в счётчики уже не попадёт.
        var cancelled = await massActionRepository.TryTransitionJob(
            tenantId, jobId,
            [MassActionJobStatus.InProgress, MassActionJobStatus.Paused],
            MassActionJobStatus.Cancelled, ct)
            ?? throw new MassActionValidationException($"MassAction job in status {job.Status} cannot be cancelled");

        await massActionRepository.DeleteTargets(jobId, ct);
        await massActionRepository.MarkTargetsPurged(jobId, ct);
        cancelled.TargetsPurged = true;

        logger.LogInformation("MassAction job cancelled JobId={JobId} TenantId={TenantId}", jobId, tenantId);

        return ToDto(cancelled);
    }

    public async Task<MassActionJobDto> RetryFailed(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct)
    {
        var job = await GetScopedJob(tenantId, spaceId, jobId, ct);

        if (job.Status is not (MassActionJobStatus.InProgress or MassActionJobStatus.Completed))
            throw new MassActionValidationException($"MassAction job in status {job.Status} cannot retry failed targets");

        var flipped = await massActionRepository.RetryFailedTargets(jobId, ct);

        if (flipped == 0)
            return ToDto(job);

        // Счётчики пересчитываются точно (Failed-цели вернулись в Pending), завершённое
        // задание возвращается в работу — его подхватит воркер
        var progress = await massActionRepository.RecountProgress(jobId, job.Progress.Total, ct);
        await massActionRepository.SetProgress(jobId, progress, ct);

        await massActionRepository.TryTransitionJob(
            tenantId, jobId, [MassActionJobStatus.Completed], MassActionJobStatus.InProgress, ct);

        logger.LogInformation(
            "MassAction job retry-failed JobId={JobId} TenantId={TenantId} Flipped={Flipped}",
            jobId, tenantId, flipped);

        var fresh = await massActionRepository.GetJob(tenantId, jobId, ct);
        return ToDto(fresh ?? job);
    }

    public async Task<MassActionJobsDto> SearchJobs(SearchMassActionJobsRequestDto request, CancellationToken ct)
    {
        if (request.TenantId == Guid.Empty)
            throw new MassActionValidationException("TenantId is required");
        if (request.SpaceIds != null && request.SpaceIds.Contains(Guid.Empty))
            throw new MassActionValidationException("SpaceIds must not contain an empty guid");
        if (request.BotIds != null && request.BotIds.Contains(Guid.Empty))
            throw new MassActionValidationException("BotIds must not contain an empty guid");
        if (request.Limit <= 0 || request.Limit > 100)
            throw new MassActionValidationException("Limit must be between 1 and 100");

        var list = await massActionRepository.SearchJobs(
            request.TenantId,
            request.SpaceIds,
            request.BotIds,
            request.Statuses,
            request.CursorId,
            request.Limit + 1,
            ct);

        var hasMore = list.Count > request.Limit;
        var items = hasMore ? list.Take(request.Limit).ToList() : list;

        return new MassActionJobsDto(
            HasMore: hasMore,
            NextCursorId: hasMore ? items[^1].Id : null,
            Jobs: items.Select(ToDto).ToList());
    }

    public async Task<MassActionTargetsDto> SearchTargets(SearchMassActionTargetsRequestDto request, CancellationToken ct)
    {
        if (request.Limit <= 0 || request.Limit > 1000)
            throw new MassActionValidationException("Limit must be between 1 and 1000");

        _ = await GetScopedJob(request.TenantId, request.SpaceId, request.JobId, ct);

        var list = await massActionRepository.SearchTargets(
            request.TenantId,
            request.JobId,
            request.Statuses,
            request.CursorId,
            request.Limit + 1,
            ct);

        var hasMore = list.Count > request.Limit;
        var items = hasMore ? list.Take(request.Limit).ToList() : list;

        return new MassActionTargetsDto(
            HasMore: hasMore,
            NextCursorId: hasMore ? items[^1].Id : null,
            Targets: items
                .Select(t => new MassActionTargetDto(t.Id, t.ChatId, t.Status, t.Error, t.ProcessedAt))
                .ToList());
    }
    #endregion

    #region private
    // Скоуп-чек пер-джобных операций: несовпадение tenant/space неотличимо от
    // несуществующего задания (паттерн копирования воронок).
    private async Task<MassActionJobDocument> GetScopedJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty)
            throw new MassActionValidationException("TenantId is required");
        if (spaceId == Guid.Empty)
            throw new MassActionValidationException("SpaceId is required");

        var job = await massActionRepository.GetJob(tenantId, jobId, ct);

        if (job == null || job.SpaceId != spaceId)
            throw new KeyNotFoundException($"MassAction job id={jobId} not found");

        return job;
    }

    private void ValidateCreateRequest(CreateMassActionJobDto dto)
    {
        if (dto.TenantId == Guid.Empty)
            throw new MassActionValidationException("TenantId is required");
        if (dto.SpaceId == Guid.Empty)
            throw new MassActionValidationException("SpaceId is required");
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new MassActionValidationException("Name is required");
        if (dto.BotIds != null && dto.BotIds.Contains(Guid.Empty))
            throw new MassActionValidationException("BotIds must not contain an empty guid");
        if (dto.DefaultFilter != null && dto.SmartFilter != null)
            throw new MassActionValidationException("Use either 'defaultFilter' or 'smartFilter', not both");
        if (!dto.SelectAll && (dto.IncludeChatIds == null || dto.IncludeChatIds.Count == 0))
            throw new MassActionValidationException("IncludeChatIds is required when selectAll is false");

        var changes = dto.Changes
            ?? throw new MassActionValidationException("Changes are required");

        var hasAny = changes.Move != null
            || changes.Status.HasValue
            || changes.RemoveTagIds is { Count: > 0 }
            || changes.AddTagIds is { Count: > 0 }
            || changes.MarkRead;

        if (!hasAny)
            throw new MassActionValidationException("At least one change is required (move, status, tags or markRead)");

        if (changes.Status.HasValue && !AllowedStatuses.Contains(changes.Status.Value))
            throw new MassActionValidationException(
                $"Status {changes.Status.Value} is not allowed for mass actions (allowed: {string.Join(", ", AllowedStatuses)})");

        ValidateTags(changes);

        if (changes.Move is SetPositionMove position)
            ValidatePosition(dto, position);
    }

    private static void ValidateTags(MassActionChangesDto changes)
    {
        var removeIds = changes.RemoveTagIds ?? [];
        var addIds = changes.AddTagIds ?? [];

        if (removeIds.Contains(Guid.Empty))
            throw new MassActionValidationException("RemoveTagIds must not contain an empty guid");

        if (addIds.Contains(Guid.Empty))
            throw new MassActionValidationException("AddTagIds must not contain an empty guid");

        var both = removeIds.Intersect(addIds).ToList();
        if (both.Count > 0)
            throw new MassActionValidationException(
                $"Tags cannot be both removed and added: {string.Join(", ", both)}");
    }

    // Снапшот имён на момент создания: документ задания самодостаточен для исполнителя,
    // переименование тега после запуска на идущий джоб не влияет. Новые теги
    // масс-действием не создаются — несуществующий id это опечатка клиента, 400.
    private async Task<List<TagDocument>> ResolveAddTags(Guid tenantId, List<Guid>? addTagIds)
    {
        var ids = addTagIds?.Distinct().ToList() ?? [];
        if (ids.Count == 0)
            return [];

        var tenantTags = await tenantTagsRepository.GetByIds(tenantId, ids);
        var names = tenantTags.ToDictionary(t => t.TagId, t => t.TagName);

        var missing = ids.Where(id => !names.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            throw new MassActionValidationException(
                $"AddTagIds: tags not found: {string.Join(", ", missing)}");

        return ids.Select(id => new TagDocument { Id = id, Name = names[id] }).ToList();
    }

    // Привязка к кампании: снапшот кампании (имя + точка входа выбранного флоу) снимается
    // при создании задания — исполнителю пер-лид остаётся только регистрация BindLead.
    // Кампания должна существовать (campaigns отдаёт её с Alive-фильтром), принадлежать
    // спейсу задания, выбранный флоу — быть настроенным, а его воронка — валидной точкой
    // перемещения (та же проверка, что у setPosition).
    private async Task<BindCampaignMoveDocument?> ResolveBindCampaign(CreateMassActionJobDto dto, CancellationToken ct)
    {
        if (dto.Changes.Move is not BindCampaignMove bind)
            return null;

        var campaign = await campaignClient.GetCampaignBindInfo(dto.TenantId, bind.CampaignId, ct)
            ?? throw new MassActionValidationException($"Campaign {bind.CampaignId} not found");

        // Чужой спейс — как несуществующая кампания
        if (campaign.SpaceId != dto.SpaceId)
            throw new MassActionValidationException($"Campaign {bind.CampaignId} not found");

        var entry = bind.Flow == CampaignBindTrafficType.Paid
            ? campaign.PaidFunnelEntry
            : campaign.OrganicFunnelEntry;

        if (entry is null)
            throw new MassActionValidationException(
                $"Campaign {bind.CampaignId} has no {bind.Flow} funnel entry configured");

        ValidatePosition(dto, new SetPositionMove(entry.FunnelId, entry.FlowId, entry.NodeId));

        return new BindCampaignMoveDocument
        {
            CampaignId = bind.CampaignId,
            Flow = bind.Flow,
            CampaignName = campaign.Name,
            FunnelId = entry.FunnelId,
            FlowId = entry.FlowId,
            NodeId = entry.NodeId
        };
    }

    // Валидация против кеша воронок — того же источника, по которому исполнитель будет
    // двигать лидов: чего нет в кеше, туда и перенести нельзя.
    private void ValidatePosition(CreateMassActionJobDto dto, SetPositionMove position)
    {
        var funnel = funnelCache.GetFunnel(position.FunnelId)
            ?? throw new MassActionValidationException($"Funnel {position.FunnelId} not found");

        // Чужой тенант/спейс — как несуществующая воронка
        if (funnel.TenantId != dto.TenantId || funnel.SpaceId != dto.SpaceId)
            throw new MassActionValidationException($"Funnel {position.FunnelId} not found");

        var flow = funnel.Flows.FirstOrDefault(f => f.Id == position.FlowId)
            ?? throw new MassActionValidationException(
                $"Flow {position.FlowId} not found in funnel {position.FunnelId}");

        if (flow.Nodes.All(n => n.Id != position.NodeId))
            throw new MassActionValidationException(
                $"Node {position.NodeId} not found in flow {position.FlowId}");
    }

    // Для UI: чем была задана аудитория. Сами списки include/exclude не храним —
    // итоговая выборка и так лежит в целях, в документе задания достаточно счётчиков.
    private static string? SerializeFilter(CreateMassActionJobDto dto)
    {
        var hasAudienceDetails = !dto.SelectAll
            || dto.DefaultFilter != null
            || dto.SmartFilter != null
            || dto.ExcludeChatIds is { Count: > 0 };

        if (!hasAudienceDetails)
            return null;

        return JsonSerializer.Serialize(new
        {
            selectAll = dto.SelectAll,
            includeCount = dto.IncludeChatIds?.Count ?? 0,
            excludeCount = dto.ExcludeChatIds?.Count ?? 0,
            defaultFilter = dto.DefaultFilter,
            smartFilter = dto.SmartFilter
        });
    }

    private static MassActionChangesDocument ToDocument(
        MassActionChangesDto dto,
        List<TagDocument> addTags,
        BindCampaignMoveDocument? bindCampaign) => new()
    {
        Move = dto.Move switch
        {
            null => null,
            SetPositionMove p => new SetPositionMoveDocument { FunnelId = p.FunnelId, FlowId = p.FlowId, NodeId = p.NodeId },
            RepeatCurrentNodeMove => new RepeatCurrentNodeMoveDocument(),
            NextNodeMove => new NextNodeMoveDocument(),
            BindCampaignMove => bindCampaign!, // собран и провалидирован в ResolveBindCampaign
            _ => throw new MassActionValidationException($"Unsupported move type: {dto.Move.GetType().Name}")
        },
        Status = dto.Status,
        RemoveTagIds = dto.RemoveTagIds?.Distinct().ToList() ?? [],
        AddTags = addTags,
        MarkRead = dto.MarkRead
    };

    private static MassActionChangesDto ToChangesDto(MassActionChangesDocument doc) => new()
    {
        Move = doc.Move switch
        {
            null => null,
            SetPositionMoveDocument p => new SetPositionMove(p.FunnelId, p.FlowId, p.NodeId),
            RepeatCurrentNodeMoveDocument => new RepeatCurrentNodeMove(),
            NextNodeMoveDocument => new NextNodeMove(),
            BindCampaignMoveDocument b => new BindCampaignMove(b.CampaignId, b.Flow),
            _ => null
        },
        Status = doc.Status,
        RemoveTagIds = doc.RemoveTagIds.Count > 0 ? doc.RemoveTagIds : null,
        AddTagIds = doc.AddTags.Count > 0
            ? doc.AddTags.Select(t => t.Id).ToList()
            : null,
        MarkRead = doc.MarkRead
    };

    private static MassActionJobDto ToDto(MassActionJobDocument job)
    {
        var p = job.Progress;
        var processed = p.Succeeded + p.Unchanged + p.Skipped + p.Failed;

        var elapsed = ((job.CompletedAt ?? DateTime.UtcNow) - job.CreatedAt).TotalSeconds;
        double? speed = processed > 0 && elapsed >= 1 ? processed / elapsed : null;

        var remaining = p.Total - processed;
        DateTime? eta = job.Status == MassActionJobStatus.InProgress && speed is > 0 && remaining > 0
            ? DateTime.UtcNow.AddSeconds(remaining / speed.Value)
            : null;

        return new MassActionJobDto(
            Id: job.Id,
            TenantId: job.TenantId,
            SpaceId: job.SpaceId,
            BotIds: job.BotIds,
            Name: job.Name,
            AuthorId: job.AuthorId,
            AuthorName: job.AuthorName,
            Changes: ToChangesDto(job.Changes),
            Status: job.Status,
            Progress: new MassActionProgressDto(
                Total: p.Total,
                Succeeded: p.Succeeded,
                Unchanged: p.Unchanged,
                Skipped: p.Skipped,
                Failed: p.Failed,
                Processed: processed,
                Percent: p.Total > 0 ? Math.Round(processed * 100.0 / p.Total, 2) : 100,
                ItemsPerSecond: speed is null ? null : Math.Round(speed.Value, 2),
                EstimatedCompletionAt: eta),
            WaitingReason: job.WaitingReason,
            CreatedAt: job.CreatedAt,
            CompletedAt: job.CompletedAt);
    }
    #endregion
}
