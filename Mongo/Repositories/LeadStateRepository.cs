using MongoDB.Bson;
using MongoDB.Driver;
using states.Dtos.Funnels;
using states.Mongo.Documents;
using states.Mongo.Documents.LeadEvents;
using states.Mongo.Documents.Outbox;
using states.Mongo.Mappers;
using states.Services.CampaignClient;
using states.Services.FunnelService.Application;
using states.Services.LeadEventsService.Application;
using states.Services.LeadService;

namespace states.Mongo.Repositories;

public class LeadStateRepository : ILeadStateRepository
{
    private readonly IMongoCollection<FunnelLeadState> collection;
    private readonly IMongoCollection<OutboxDocument> outbox;
    private readonly IMongoCollection<LeadEventBaseDocument> leadEvents;
    private readonly IMongoCollection<ActionTaskDocument> actionTasks;
    private readonly IMongoCollection<PushTaskDocument> pushTasks;

    public LeadStateRepository(MongoContext context, ILogger<LeadStateRepository> logger)
    {
        collection = context.LeadStates;
        outbox = context.Outbox;
        leadEvents = context.LeadEvents;
        actionTasks = context.ActionTasks;
        pushTasks = context.PushTasks;
        this.logger = logger;
    }

    private readonly ILogger<LeadStateRepository> logger;

    #region reads
    public async Task<FunnelLeadState> GetLeadState(Guid leadStateId, CancellationToken ct)
    {
        var state = await collection
            .Find(x => x.Id == leadStateId)
            .FirstOrDefaultAsync(ct);

        if (state is null)
            throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

        return state;
    }

    public async Task<LeadFunnelStatus?> GetStatus(Guid leadStateId, CancellationToken ct)
    {
        var projected = await collection
            .Find(x => x.Id == leadStateId)
            .Project(x => new { x.Status })
            .FirstOrDefaultAsync(ct);

        return projected?.Status;
    }

    public async Task<FunnelLeadState?> GetLeadStateByChatId(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct)
    {
        return await collection
            .Find(x => x.TenantId == tenantId && x.BotId == botId && x.ChatId == chatId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<FunnelLeadState?> GetLeadStateByChatId(Guid tenantId, Guid chatId, CancellationToken ct)
    {
        return await collection
            .Find(x => x.TenantId == tenantId && x.ChatId == chatId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<FunnelLeadState?> ClaimWaitingLeadByChatId(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.And(
            Builders<FunnelLeadState>.Filter.Eq(x => x.TenantId, tenantId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.BotId, botId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.ChatId, chatId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.Status, LeadFunnelStatus.Waiting)
        );

        var update = Builders<FunnelLeadState>.Update
            .Set(x => x.Status, LeadFunnelStatus.Nothing);

        // ReturnDocument.Before — возвращаем документ до обновления,
        // чтобы проверить actions прямо в памяти без лишнего запроса.
        // Если другой воркер уже сменил статус — filter не совпадёт и вернётся null.
        return await collection.FindOneAndUpdateAsync(filter, update,
            new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.Before }, ct);
    }

    // Один leadId может встречаться в нескольких FunnelLeadState — кампания может вести лида
    // через несколько ботов одновременно, и у каждого бота свой документ состояния.
    // Сортировка по createdAt обязательна: вызывающие (постбэки, AutoActions) работают с [0]
    // как с самым первым состоянием лида, а без сортировки порядок выдачи Mongo не определён.
    // Tie-break по Id (Guid v7, монотонный по времени) — на случай одинаковых createdAt.
    public async Task<List<FunnelLeadState>> GetLeadStatesByLeadId(Guid tenantId, string leadId, CancellationToken ct)
    {
        return await collection
            .Find(x => x.TenantId == tenantId && x.LeadId == leadId)
            .Sort(Builders<FunnelLeadState>.Sort
                .Ascending(x => x.CreatedAt)
                .Ascending(x => x.Id))
            .ToListAsync(ct);
    }

    public async Task<bool> AreAllActionsFinished(Guid leadStateId, Guid nodeId, CancellationToken ct)
    {
        var state = await collection
            .Find(x => x.Id == leadStateId)
            .FirstOrDefaultAsync(ct);

        if (state is null) return false;

        var currentLog = state.StatesLog.LastOrDefault(s => s.NodeId == nodeId && s.LeftAt == null);
        if (currentLog is null) return false;
        if (currentLog.ActionsLog.Count == 0) return true;

        // Failed/Cancelled — тоже терминальные: упавший некритичный экшен не должен навсегда
        // держать ноду незавершённой, иначе лид замирает в воронке (инцидент 2026-08-19).
        return currentLog.ActionsLog.All(a =>
            a.Status is ActionStatus.Completed or ActionStatus.Failed or ActionStatus.Cancelled);
    }
    #endregion

    #region writes
    public async Task<FunnelLeadState> CreateLeadState(FunnelLeadState state, CancellationToken ct)
    {
        await InTransaction(async session =>
        {
            // Депозиты и postback-параметры относятся к лиду, а не к боту, поэтому новый документ
            // не стартует с нуля: депозитные агрегаты пересчитываем из leadEvents (источник истины
            // по депозитам), параметры копируем из уже существующего состояния этого лида.
            var deposits = await ComputeDepositAggregates(session, state.TenantId, state.LeadId, ct);
            if (deposits is not null)
            {
                state.TotalDepositAmount = deposits.Total;
                state.FirstDepositAmount = deposits.First;
                state.LastDepositAmount = deposits.Last;
                state.DepositCount = deposits.Count;
                state.CurrencyCode = deposits.CurrencyCode;
            }

            var sibling = await collection
                .Find(session, x => x.TenantId == state.TenantId && x.LeadId == state.LeadId)
                .FirstOrDefaultAsync(ct);

            if (sibling is not null)
            {
                // База — параметры уже живущего состояния этого лида, поверх — начальные
                // параметры нового состояния (задаются явно при входе, например перенесённые
                // миграцией custom fields): при совпадении ключей явное значение важнее
                // скопированного. Раньше здесь была простая перезапись копией sibling — до
                // появления начальных параметров это было эквивалентно.
                var merged = new Dictionary<string, string>(sibling.PostbackParameters);

                foreach (var (key, value) in state.PostbackParameters)
                    merged[key] = value;

                state.PostbackParameters = merged;

                // adParameters рождаются ровно один раз — при первом касании воронки лидом
                // (создание самого первого его состояния). Все последующие состояния наследуют
                // словарь sibling-а как есть, даже пустой; словарь текущего входа отбрасывается:
                // повторный вход через другого бота — не новая атрибуция. Так у всех состояний
                // лида словарь эквивалентен словарю первого касания.
                state.AdParameters = new Dictionary<string, string>(sibling.AdParameters);
            }

            await collection.InsertOneAsync(session, state, cancellationToken: ct);

            // Начальные теги (в проекции базы) и postback-параметры едут пассажирами в
            // created-событии, а не отдельными LeadTagChanged/LeadPostbackParametersChanged следом:
            // при массовой материализации каждое дополнительное событие на лида кратно раздувает
            // волну outbox → Kafka → tgengine.
            // campaign/source теперь в базовой проекции — их заполняет FromState
            var created = LeadStateOutboxDocument.FromState<LeadStateCreatedOutboxDocument>(state);
            created.PostbackParameters = state.PostbackParameters;
            created.AdParameters = state.AdParameters;

            await outbox.InsertOneAsync(session, created, cancellationToken: ct);
        }, ct);

        return state;
    }

    public async Task UpdateLeadStateStatus(Guid leadStateId, LeadFunnelStatus status, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);

        // Инвариант: у не-Blocked статуса блок-полей нет. Blocked сюда не приходит
        // (блокировки идут через Mark*/Unblock*-методы), а перевод Lead-блока в другой
        // статус (PATCH: Blocked(Lead) → Manual) не должен оставлять висячие
        // preBlockStatus/blockedBy. У незаблокированных лидов поля и так пусты — no-op.
        var update = Builders<FunnelLeadState>.Update
            .Set(x => x.Status, status)
            .Set(x => x.PreBlockStatus, (LeadFunnelStatus?)null)
            .Set(x => x.BlockedBy, (LeadBlockSource?)null)
            .Inc(x => x.Version, 1);

        await InTransaction(async session =>
        {
            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            if (updated is null)
                throw new KeyNotFoundException($"Lead state Id={leadStateId} not found.");

            await outbox.InsertOneAsync(
                session,
                LeadStateOutboxDocument.FromState<LeadStatusChangedOutboxDocument>(updated),
                cancellationToken: ct);
        }, ct);
    }

    // Waiting пишется обработчиком входящих сообщений уже после захвата лида (Claim), и эта запись
    // гоняется с ExecuteTransition из воркера: если воркер успел перевести лида на следующую ноду,
    // безусловный Set(Waiting) затёр бы FinishStatus новой ноды и заблокировал автопереход
    // (guard Status == Nothing в ActionWorkerService). Поэтому пишем только если лид всё ещё
    // на той же ноде со статусом Nothing — иначе молча выходим.
    public async Task TrySetWaitingIfStillOnNode(Guid leadStateId, Guid nodeId, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.And(
            Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.NodeId, nodeId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.Status, LeadFunnelStatus.Nothing));

        var update = Builders<FunnelLeadState>.Update
            .Set(x => x.Status, LeadFunnelStatus.Waiting)
            .Inc(x => x.Version, 1);

        await InTransaction(async session =>
        {
            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            if (updated is null)
                return;

            await outbox.InsertOneAsync(
                session,
                LeadStateOutboxDocument.FromState<LeadStatusChangedOutboxDocument>(updated),
                cancellationToken: ct);
        }, ct);
    }

    #region for chats
    public async Task UpdateLeadStateStatusByChatId(Guid chatId, LeadFunnelStatus status, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.ChatId, chatId);
        var update = Builders<FunnelLeadState>.Update
            .Set(x => x.Status, status)
            .Inc(x => x.Version, 1);

        await InTransaction(async session =>
        {
            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            if (updated is null)
                throw new KeyNotFoundException($"Lead state chatId={chatId} not found.");

            await outbox.InsertOneAsync(
                session,
                LeadStateOutboxDocument.FromState<LeadStatusChangedOutboxDocument>(updated),
                cancellationToken: ct);
        }, ct);
    }

    // Сохраняем текущий статус в preBlockStatus перед тем, как затереть его на Blocked,
    // чтобы при разблокировке можно было вернуть лида ровно туда, где он был.
    // Если лид уже Blocked — ничего не делаем, чтобы не затереть уже сохранённый preBlockStatus.
    public async Task<FunnelLeadState?> TryMarkFirstContact(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.And(
            Builders<FunnelLeadState>.Filter.Eq(x => x.TenantId, tenantId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.BotId, botId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.ChatId, chatId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.FirstContactAt, null));

        var update = Builders<FunnelLeadState>.Update
            .Set(x => x.FirstContactAt, DateTime.UtcNow);

        // Если контакт уже отмечен (или лид не найден) — filter не совпадёт и вернётся null,
        // так что событие Contact пишется ровно один раз даже при конкурентных сигналах.
        return await collection.FindOneAndUpdateAsync(filter, update,
            new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After }, ct);
    }

    public async Task SetLastIncomingAt(Guid tenantId, Guid botId, Guid chatId, DateTime at, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.And(
            Builders<FunnelLeadState>.Filter.Eq(x => x.TenantId, tenantId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.BotId, botId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.ChatId, chatId));

        var update = Builders<FunnelLeadState>.Update
            .Max(x => x.LastIncomingAt, at);

        // $max вместо $set — при переупорядоченной обработке конкурентных сигналов
        // дата не откатится назад.
        await MongoHelpers.RetryOnConnectionLoss(() => collection.UpdateManyAsync(filter, update, cancellationToken: ct), logger);
    }

    // Блокирует все lead states чата. PreBlockStatus у каждого свой, поэтому по одному
    // документу (filter по Id), а не UpdateMany. Это Lead-блок (лид сам заблокировал бота):
    // уже заблокированные документы не трогаем — в частности, операторский блок (BlockedBy =
    // Operator) не понижается до Lead и не теряет сохранённый PreBlockStatus.
    public async Task<List<FunnelLeadState>> MarkBlockedByChatId(Guid chatId, CancellationToken ct)
    {
        var candidates = await collection
            .Find(x => x.ChatId == chatId && x.Status != LeadFunnelStatus.Blocked)
            .ToListAsync(ct);

        var blocked = new List<FunnelLeadState>();

        foreach (var existing in candidates)
        {
            var filter = Builders<FunnelLeadState>.Filter.And(
                Builders<FunnelLeadState>.Filter.Eq(x => x.Id, existing.Id),
                Builders<FunnelLeadState>.Filter.Ne(x => x.Status, LeadFunnelStatus.Blocked));

            var update = Builders<FunnelLeadState>.Update
                .Set(x => x.PreBlockStatus, existing.Status)
                .Set(x => x.Status, LeadFunnelStatus.Blocked)
                .Set(x => x.BlockedBy, LeadBlockSource.Lead)
                .Inc(x => x.Version, 1);

            var updated = await ApplyStatusChange(filter, update, ct);
            if (updated is not null)
                blocked.Add(updated);
        }

        return blocked;
    }

    // Ручная блокировка оператором (BlockedBy = Operator): входящее сообщение такой блок
    // не снимает (см. фильтр в UnblockByChatId), разблокирует только оператор. Накрывает
    // все lead states чата, как и MarkBlockedByChatId. Уже заблокированному лидом (Lead)
    // документу статус и PreBlockStatus не трогаем, но блок усиливаем до операторского.
    // Возвращает все затронутые стейты — по ним вызывающий снимает задачи.
    public async Task<List<FunnelLeadState>> MarkBlockedManuallyByChatId(Guid chatId, CancellationToken ct)
    {
        var candidates = await collection
            .Find(x => x.ChatId == chatId)
            .ToListAsync(ct);

        var blocked = new List<FunnelLeadState>();

        foreach (var existing in candidates)
        {
            if (existing.Status == LeadFunnelStatus.Blocked)
            {
                if (existing.BlockedBy != LeadBlockSource.Operator)
                {
                    // Статус не меняется — событие в outbox не нужно, только усиление блока.
                    await collection.UpdateOneAsync(
                        x => x.Id == existing.Id && x.Status == LeadFunnelStatus.Blocked,
                        Builders<FunnelLeadState>.Update.Set(x => x.BlockedBy, LeadBlockSource.Operator),
                        cancellationToken: ct);

                    existing.BlockedBy = LeadBlockSource.Operator;
                }

                blocked.Add(existing);
                continue;
            }

            var filter = Builders<FunnelLeadState>.Filter.And(
                Builders<FunnelLeadState>.Filter.Eq(x => x.Id, existing.Id),
                Builders<FunnelLeadState>.Filter.Ne(x => x.Status, LeadFunnelStatus.Blocked));

            var update = Builders<FunnelLeadState>.Update
                .Set(x => x.PreBlockStatus, existing.Status)
                .Set(x => x.Status, LeadFunnelStatus.Blocked)
                .Set(x => x.BlockedBy, LeadBlockSource.Operator)
                .Inc(x => x.Version, 1);

            var updated = await ApplyStatusChange(filter, update, ct);
            if (updated is not null)
            {
                blocked.Add(updated);
            }
            else
            {
                // Конкурентный Lead-блок успел первым (filter не совпал) — статус уже Blocked,
                // остаётся только усилить его до операторского.
                await collection.UpdateOneAsync(
                    x => x.Id == existing.Id && x.Status == LeadFunnelStatus.Blocked,
                    Builders<FunnelLeadState>.Update.Set(x => x.BlockedBy, LeadBlockSource.Operator),
                    cancellationToken: ct);
            }
        }

        return blocked;
    }

    // Возвращает Blocked-лидов чата в статус до блокировки (preBlockStatus).
    // Если preBlockStatus не сохранён (документ заблокирован до появления этого поля) — в Waiting.
    // Снимает ТОЛЬКО Lead-блоки (автоснятие входящим сообщением): операторский блок
    // (BlockedBy = Operator) входящее не трогает — его снимает оператор другим статусом
    // (см. UnblockManuallyByChatId). Документы без BlockedBy (заблокированы до внедрения
    // поля) считаются Lead-блоками — $ne покрывает и null, и отсутствие поля.
    public async Task<List<FunnelLeadState>> UnblockByChatId(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct)
    {
        var candidates = await collection
            .Find(x => x.TenantId == tenantId && x.BotId == botId && x.ChatId == chatId
                && x.Status == LeadFunnelStatus.Blocked
                && x.BlockedBy != LeadBlockSource.Operator)
            .ToListAsync(ct);

        var unblocked = new List<FunnelLeadState>();

        foreach (var existing in candidates)
        {
            var filter = Builders<FunnelLeadState>.Filter.And(
                Builders<FunnelLeadState>.Filter.Eq(x => x.Id, existing.Id),
                Builders<FunnelLeadState>.Filter.Eq(x => x.Status, LeadFunnelStatus.Blocked),
                Builders<FunnelLeadState>.Filter.Ne(x => x.BlockedBy, LeadBlockSource.Operator));

            var update = Builders<FunnelLeadState>.Update
                .Set(x => x.Status, existing.PreBlockStatus ?? LeadFunnelStatus.Waiting)
                .Set(x => x.PreBlockStatus, (LeadFunnelStatus?)null)
                .Set(x => x.BlockedBy, (LeadBlockSource?)null)
                .Inc(x => x.Version, 1);

            var updated = await ApplyStatusChange(filter, update, ct);
            if (updated is not null)
                unblocked.Add(updated);
        }

        return unblocked;
    }

    // Ручная разблокировка оператором: снимает ТОЛЬКО операторские блоки чата. Целевой стейт
    // (тот, которому оператор ставил статус) получает targetStatus, остальные стейты чата —
    // свой PreBlockStatus, как при автоснятии Lead-блока. Возвращает разблокированные стейты —
    // активным на ноде (Nothing/Waiting) вызывающий пересоздаёт задачи.
    public async Task<List<FunnelLeadState>> UnblockManuallyByChatId(
        Guid chatId,
        Guid targetLeadStateId,
        LeadFunnelStatus targetStatus,
        CancellationToken ct)
    {
        var candidates = await collection
            .Find(x => x.ChatId == chatId
                && x.Status == LeadFunnelStatus.Blocked
                && x.BlockedBy == LeadBlockSource.Operator)
            .ToListAsync(ct);

        var unblocked = new List<FunnelLeadState>();

        foreach (var existing in candidates)
        {
            var status = existing.Id == targetLeadStateId
                ? targetStatus
                : existing.PreBlockStatus ?? LeadFunnelStatus.Waiting;

            var filter = Builders<FunnelLeadState>.Filter.And(
                Builders<FunnelLeadState>.Filter.Eq(x => x.Id, existing.Id),
                Builders<FunnelLeadState>.Filter.Eq(x => x.Status, LeadFunnelStatus.Blocked));

            var update = Builders<FunnelLeadState>.Update
                .Set(x => x.Status, status)
                .Set(x => x.PreBlockStatus, (LeadFunnelStatus?)null)
                .Set(x => x.BlockedBy, (LeadBlockSource?)null)
                .Inc(x => x.Version, 1);

            var updated = await ApplyStatusChange(filter, update, ct);
            if (updated is not null)
                unblocked.Add(updated);
        }

        return unblocked;
    }

    // Смена статуса + запись в outbox одной транзакцией — общий хвост блокировки/разблокировки.
    private async Task<FunnelLeadState?> ApplyStatusChange(
        FilterDefinition<FunnelLeadState> filter,
        UpdateDefinition<FunnelLeadState> update,
        CancellationToken ct)
    {
        FunnelLeadState? updated = null;

        await InTransaction(async session =>
        {
            updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            if (updated is null)
                return;

            await outbox.InsertOneAsync(
                session,
                LeadStateOutboxDocument.FromState<LeadStatusChangedOutboxDocument>(updated),
                cancellationToken: ct);
        }, ct);

        return updated;
    }

    // Перезаписывает actions у текущей (открытой, leftAt == null) ноды в statesLog.
    // Используется при разблокировке лида: старые action tasks были отменены вместе с блокировкой,
    // и их нужно пересоздать заново для ноды, на которой лид остановился.
    public async Task ResetCurrentNodeActions(Guid leadStateId, List<ActionStatusEntry> actions, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);

        var update = Builders<FunnelLeadState>.Update
            .Set("statesLog.$[currentState].actions", actions)
            .Inc(x => x.Version, 1);

        var arrayFilters = new List<ArrayFilterDefinition>
        {
            new BsonDocumentArrayFilterDefinition<FunnelLeadState>(
                new BsonDocument("currentState.leftAt", BsonNull.Value))
        };

        await collection.UpdateOneAsync(filter, update, new UpdateOptions { ArrayFilters = arrayFilters }, ct);
    }
    #endregion

    public async Task SetLeadFunnelPosition(
        Guid leadStateId,
        Guid funnelId,
        string funnelName,
        Guid flowId,
        string flowName,
        Guid nodeId,
        string nodeLabel,
        LeadFunnelStatus status,
        List<ActionStatusEntry> actions,
        Guid? exitEdgeId,
        bool preserveBlocked,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);

        var closeCurrentState = Builders<FunnelLeadState>.Update
            .Set(x => x.FunnelId, funnelId)
            .Set(x => x.FunnelName, funnelName)
            .Set(x => x.FlowId, flowId)
            .Set(x => x.FlowName, flowName)
            .Set(x => x.NodeId, nodeId)
            .Set(x => x.NodeLabel, nodeLabel)
            .Set("statesLog.$[currentState].leftAt", now)
            .Set("statesLog.$[currentState].exitEdgeId", exitEdgeId);

        // Заблокированный лид остаётся Blocked при перемещении по воронке (постбэком): целевой
        // статус кладём в PreBlockStatus, чтобы UnblockByChatId восстановил именно его после
        // того, как лид разблокирует бота. Иначе пишем статус напрямую (обычный переход).
        closeCurrentState = preserveBlocked
            ? closeCurrentState.Set(x => x.PreBlockStatus, status)
            : closeCurrentState.Set(x => x.Status, status);

        var arrayFilters = new List<ArrayFilterDefinition>
        {
            new BsonDocumentArrayFilterDefinition<FunnelLeadState>(
                new BsonDocument("currentState.leftAt", BsonNull.Value))
        };

        var pushNextState = Builders<FunnelLeadState>.Update
            .Push(x => x.StatesLog, new StateLogEntry
            {
                NodeId = nodeId,
                EnteredAt = now,
                ActionsLog = actions
            })
            .Inc(x => x.Version, 1);

        await InTransaction(async session =>
        {
            var result = await collection.UpdateOneAsync(
                session, filter, closeCurrentState,
                new UpdateOptions { ArrayFilters = arrayFilters },
                ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, pushNextState,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            // Проекция снимается с документа после обеих записей: у заблокированного лида
            // (preserveBlocked) в событии уедет фактический Blocked, а не целевой статус.
            await outbox.InsertOneAsync(
                session,
                LeadStateOutboxDocument.FromState<LeadFunnelPositionChangedOutboxDocument>(updated!),
                cancellationToken: ct);
        }, ct);
    }

    //public async Task MoveToNode(Guid leadStateId, Guid edgeId, Guid nextNodeId, List<ActionStatusEntry> actions, CancellationToken ct)
    //{
    //    var now = DateTime.UtcNow;
    //    var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);

    //    var closeCurrentState = Builders<FunnelLeadState>.Update
    //        .Set(x => x.NodeId, nextNodeId)
    //        .Set("statesLog.$[currentState].leftAt", now)
    //        .Set("statesLog.$[currentState].exitEdgeId", new BsonBinaryData(edgeId, GuidRepresentation.Standard));

    //    var arrayFilters = new List<ArrayFilterDefinition>
    //    {
    //        new BsonDocumentArrayFilterDefinition<FunnelLeadState>(
    //            new BsonDocument("currentState.leftAt", BsonNull.Value))
    //    };

    //    var pushNextState = Builders<FunnelLeadState>.Update
    //        .Push(x => x.StatesLog, new StateLogEntry
    //        {
    //            NodeId = nextNodeId,
    //            EnteredAt = now,
    //            ActionsLog = actions
    //        })
    //        .Inc(x => x.Version, 1);

    //    await InTransaction(async session =>
    //    {
    //        var result = await collection.UpdateOneAsync(
    //            session, filter, closeCurrentState,
    //            new UpdateOptions { ArrayFilters = arrayFilters },
    //            ct);

    //        if (result.MatchedCount == 0)
    //            throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

    //        var updated = await collection.FindOneAndUpdateAsync(
    //            session, filter, pushNextState,
    //            new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
    //            ct);

    //        await outbox.InsertOneAsync(session, new LeadFunnelPositionChangedOutboxDocument
    //        {
    //            Id = Guid.CreateVersion7(),
    //            CreatedAt = DateTime.UtcNow,
    //            TenantId = updated!.TenantId,
    //            SpaceId = updated.SpaceId,
    //            BotId = updated.BotId,
    //            ChatId = updated.ChatId,
    //            LeadId = updated.LeadId,
    //            Version = updated.Version,
    //            FunnelId = updated.FunnelId,
    //            FunnelName = updated.FunnelName,
    //            FlowId = updated.FlowId,
    //            FlowName = updated.FlowName,
    //            NodeId = updated.NodeId,
    //            NodeLabel = updated.NodeLabel,                
    //            Status = updated.Status

    //        }, cancellationToken: ct);
    //    }, ct);
    //}

    public async Task UpdateTag(
        Guid leadStateId,
        TagOperation operation,
        Dtos.Funnels.Tag tag,
        Dtos.Funnels.Tag? replacementTag,
        CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);

        var tagDocument = new TagDocument()
        {
            Id = tag.Id,
            Name = tag.Name
        };

        var replacementTagDocument = (replacementTag is not null) ? new TagDocument()
        {
            Id = replacementTag.Id,
            Name = replacementTag.Name
        } : null;

        // Имена в снапшотах лида могли устареть после переименования тега, поэтому существующие
        // элементы ищем только по id, а не сравнением всего документа {id, name}: сначала пулл
        // всех элементов с задетыми id, затем (для Add/Replace) пуш тега с актуальным именем.
        // Двумя шагами ещё и потому, что $pull и $push по одному пути в одном update Mongo отклоняет.
        Guid[] pullTagIds = operation switch
        {
            TagOperation.Add => [tag.Id],
            TagOperation.Remove => [tag.Id],
            TagOperation.Replace when replacementTagDocument is not null => [tag.Id, replacementTagDocument.Id],
            _ => throw new InvalidOperationException($"Unsupported tag operation: {operation}")
        };

        var pullUpdate = Builders<FunnelLeadState>.Update.PullFilter(x => x.Tags,
            Builders<TagDocument>.Filter.In(t => t.Id, pullTagIds));

        UpdateDefinition<FunnelLeadState>? pushUpdate = operation switch
        {
            TagOperation.Add => Builders<FunnelLeadState>.Update.Push(x => x.Tags, tagDocument),
            TagOperation.Replace => Builders<FunnelLeadState>.Update.Push(x => x.Tags, replacementTagDocument!),
            _ => null
        };

        var update = Builders<FunnelLeadState>.Update.Inc(x => x.Version, 1);
        if (pushUpdate is not null)
            update = Builders<FunnelLeadState>.Update.Combine(pushUpdate, update);

        await InTransaction(async session =>
        {
            var pullResult = await collection.UpdateOneAsync(session, filter, pullUpdate, cancellationToken: ct);

            if (pullResult.MatchedCount == 0)
                throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            if (updated is null)
                throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

            var tagChanged = LeadStateOutboxDocument.FromState<LeadTagChangedOutboxDocument>(updated);
            tagChanged.Operation = operation;
            tagChanged.Tag = tagDocument;

            await outbox.InsertOneAsync(session, tagChanged, cancellationToken: ct);
        }, ct);
    }

    public async Task<bool> TryBindCampaign(
        Guid leadStateId,
        Guid campaignId,
        string? campaignName,
        string? sourceId,
        string? sourceName,
        CancellationToken ct)
    {
        // Гвард в фильтре: привязка возможна только к лиду без кампании (решение
        // масс-действий: уже привязанный — Skipped, перепривязки нет)
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId)
            & Builders<FunnelLeadState>.Filter.Eq(x => x.CampaignId, null);

        var update = Builders<FunnelLeadState>.Update
            .Set(x => x.CampaignId, campaignId)
            .Set(x => x.CampaignName, campaignName)
            .Set(x => x.SourceId, sourceId)
            .Set(x => x.SourceName, sourceName)
            .Inc(x => x.Version, 1);

        var bound = false;

        await InTransaction(async session =>
        {
            bound = false;

            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            // null — либо лида нет (вызывающий код прочитал его прямо перед вызовом,
            // так что фактически «кампания уже стоит», в т.ч. поставленная конкурентно)
            if (updated is null)
                return;

            var campaignChanged = LeadStateOutboxDocument.FromState<LeadCampaignChangedOutboxDocument>(updated);
            await outbox.InsertOneAsync(session, campaignChanged, cancellationToken: ct);

            bound = true;
        }, ct);

        return bound;
    }

    public async Task<bool> ChangeTags(
        Guid leadStateId,
        IReadOnlyCollection<Guid> removeTagIds,
        IReadOnlyCollection<Dtos.Funnels.Tag> addTags,
        CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);
        var changed = false;

        await InTransaction(async session =>
        {
            changed = false;

            var state = await collection.Find(session, filter).FirstOrDefaultAsync(ct)
                ?? throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

            // Членство считаем по id (имена в снапшоте лида могли устареть после
            // переименования тега — это не повод слать событие, как и в UpdateTag)
            var currentIds = state.Tags.Select(t => t.Id).ToHashSet();

            var hasRemovals = removeTagIds.Any(currentIds.Contains);
            var hasAdditions = addTags.Any(t => !currentIds.Contains(t.Id));

            if (!hasRemovals && !hasAdditions)
                return;

            // Как в UpdateTag: сначала пулл всех задетых id (снимаемые + добавляемые — у
            // добавляемых это заодно обновляет устаревшее имя), затем пуш добавляемых с
            // актуальными именами; $pull и $push по одному пути в одном update Mongo отклоняет.
            var pullIds = removeTagIds
                .Concat(addTags.Select(t => t.Id))
                .Distinct()
                .ToArray();

            var pullUpdate = Builders<FunnelLeadState>.Update.PullFilter(x => x.Tags,
                Builders<TagDocument>.Filter.In(t => t.Id, pullIds));

            await collection.UpdateOneAsync(session, filter, pullUpdate, cancellationToken: ct);

            var update = Builders<FunnelLeadState>.Update.Inc(x => x.Version, 1);
            if (addTags.Count > 0)
            {
                var pushUpdate = Builders<FunnelLeadState>.Update.PushEach(
                    x => x.Tags,
                    addTags.Select(t => new TagDocument { Id = t.Id, Name = t.Name }));

                update = Builders<FunnelLeadState>.Update.Combine(pushUpdate, update);
            }

            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct)
                ?? throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

            // Одно событие на всё изменение: tgengine применяет полный снапшот тегов из базы
            // события, Operation/Tag нужны только для текста системного сообщения — Manual
            // даёт существующий текст «теги обновлены: итоговый список»
            var tagChanged = LeadStateOutboxDocument.FromState<LeadTagChangedOutboxDocument>(updated);
            tagChanged.Operation = TagOperation.Manual;
            tagChanged.Tag = null;

            await outbox.InsertOneAsync(session, tagChanged, cancellationToken: ct);

            changed = true;
        }, ct);

        return changed;
    }

    public async Task SaveTags(Guid leadStateId, List<Dtos.Funnels.Tag> tags, CancellationToken ct)
    {
        
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);
        var update = Builders<FunnelLeadState>.Update
            .Set(x => x.Tags, tags.Select(t => t.ToDocument()))
            .Inc(x => x.Version, 1);

        await InTransaction(async session =>
        {
            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            if (updated is null)
                throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

            var tagsSaved = LeadStateOutboxDocument.FromState<LeadTagChangedOutboxDocument>(updated);
            tagsSaved.Operation = TagOperation.Manual;
            tagsSaved.Tag = null;

            await outbox.InsertOneAsync(session, tagsSaved, cancellationToken: ct);
        }, ct);
    }

    // Постбеки от трекера дополняют postbackParameters, а не заменяют его целиком: значения из
    // нового постбека перекрывают совпадающие ключи, остальные ключи сохраняются как есть.
    // Применяется ко всем FunnelLeadState с данным leadId — кампания может вести лида через
    // несколько ботов одновременно, и параметры относятся к лиду, а не к конкретному боту.
    public async Task MergePostbackParameters(Guid tenantId, string leadId, Dictionary<string, string> parameters, CancellationToken ct)
    {
        if (parameters.Count == 0)
            return;

        await InTransaction(async session =>
        {
            var states = await collection
                .Find(session, x => x.TenantId == tenantId && x.LeadId == leadId)
                .ToListAsync(ct);

            foreach (var state in states)
            {
                var merged = new Dictionary<string, string>(state.PostbackParameters);
                foreach (var (key, value) in parameters)
                    merged[key] = value;

                var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, state.Id);
                var update = Builders<FunnelLeadState>.Update
                    .Set(x => x.PostbackParameters, merged)
                    .Inc(x => x.Version, 1);

                var updated = await collection.FindOneAndUpdateAsync(
                    session, filter, update,
                    new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                    ct);

                if (updated is null)
                    continue;

                var parametersChanged = LeadStateOutboxDocument.FromState<LeadPostbackParametersChangedOutboxDocument>(updated);
                parametersChanged.PostbackParameters = updated.PostbackParameters;

                await outbox.InsertOneAsync(session, parametersChanged, cancellationToken: ct);
            }
        }, ct);
    }

    // Депозитные агрегаты — проекция из leadEvents (SALE/RESALE): не инкрементим счётчики,
    // а пересчитываем их из лога событий и проставляем одинаковые значения во все
    // FunnelLeadState лида (депозит относится к лиду, а не к конкретному боту).
    // Заодно это чинит уже разъехавшиеся документы при следующем депозите.
    // Обновляем состояния по одному (а не UpdateMany), чтобы на каждое выставить свою version
    // и записать в ту же транзакцию LeadDepositChangedOutboxDocument с его botId/chatId — по
    // аналогии с MergePostbackParameters. Событие несёт полный снапшот агрегатов, поэтому веер
    // одинаковых значений по чатам лида безопасен: потребитель делает last-write-wins upsert.
    public async Task<int?> RecalculateDeposits(Guid tenantId, string leadId, CancellationToken ct)
    {
        return await InTransaction(async session =>
        {
            var deposits = await ComputeDepositAggregates(session, tenantId, leadId, ct);
            if (deposits is null)
                return (int?)null;

            var states = await collection
                .Find(session, x => x.TenantId == tenantId && x.LeadId == leadId)
                .ToListAsync(ct);

            foreach (var state in states)
            {
                var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, state.Id);
                var update = Builders<FunnelLeadState>.Update
                    .Set(x => x.TotalDepositAmount, deposits.Total)
                    .Set(x => x.FirstDepositAmount, deposits.First)
                    .Set(x => x.LastDepositAmount, deposits.Last)
                    .Set(x => x.DepositCount, deposits.Count)
                    .Set(x => x.CurrencyCode, deposits.CurrencyCode)
                    .Inc(x => x.Version, 1);

                var updated = await collection.FindOneAndUpdateAsync(
                    session, filter, update,
                    new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                    ct);

                if (updated is null)
                    continue;

                var depositChanged = LeadStateOutboxDocument.FromState<LeadDepositChangedOutboxDocument>(updated);
                depositChanged.TotalDepositAmount = updated.TotalDepositAmount;
                depositChanged.FirstDepositAmount = updated.FirstDepositAmount;
                depositChanged.LastDepositAmount = updated.LastDepositAmount;
                depositChanged.DepositCount = updated.DepositCount;
                depositChanged.CurrencyCode = updated.CurrencyCode;

                await outbox.InsertOneAsync(session, depositChanged, cancellationToken: ct);
            }

            return (int?)deposits.Count;
        }, ct);
    }

    // Для разового бэкфилла: собираем уникальных лидов с депозитами. Один лид может встречаться
    // в нескольких FunnelLeadState (мультибот-кампания), поэтому дедупим по (tenantId, leadId) —
    // RecalculateDeposits затем сам разошлёт события на все состояния лида.
    public async Task<IReadOnlyList<(Guid TenantId, string LeadId)>> GetLeadIdsWithDeposits(CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.Gt(x => x.DepositCount, 0);

        var keys = await collection
            .Find(filter)
            .Project(x => new { x.TenantId, x.LeadId })
            .ToListAsync(ct);

        return keys
            .Select(k => (k.TenantId, k.LeadId))
            .Distinct()
            .ToList();
    }

    private sealed record DepositAggregates(decimal Total, decimal First, decimal Last, int Count, string CurrencyCode);

    // Считает депозитные агрегаты по логу событий лида. Учитываются только Accepted-события:
    // Duplicate (повторная доставка постбэка) и Repeat (повторное событие лида) в счётчики не входят.
    private async Task<DepositAggregates?> ComputeDepositAggregates(
        IClientSessionHandle session, Guid tenantId, string leadId, CancellationToken ct)
    {
        var filter = Builders<LeadEventBaseDocument>.Filter.And(
            Builders<LeadEventBaseDocument>.Filter.Eq(x => x.TenantId, tenantId),
            Builders<LeadEventBaseDocument>.Filter.Eq(x => x.LeadId, leadId),
            Builders<LeadEventBaseDocument>.Filter.Or(
                Builders<LeadEventBaseDocument>.Filter.OfType<SaleLeadEvent>(s => s.Status == LeadEventStatus.Accepted),
                Builders<LeadEventBaseDocument>.Filter.OfType<ResaleLeadEvent>(r => r.Status == LeadEventStatus.Accepted)));

        var events = await leadEvents
            .Find(session, filter)
            .SortBy(x => x.CreatedAt)
            .ToListAsync(ct);

        if (events.Count == 0)
            return null;

        var deposits = events
            .Select(e => e switch
            {
                SaleLeadEvent s => (Amount: s.DepositAmount, Currency: s.CurrencyCode),
                ResaleLeadEvent r => (Amount: r.DepositAmount, Currency: r.CurrencyCode),
                _ => throw new InvalidOperationException($"Unexpected lead event type: {e.GetType().Name}")
            })
            .ToList();

        return new DepositAggregates(
            Total: deposits.Sum(d => d.Amount),
            First: deposits[0].Amount,
            Last: deposits[^1].Amount,
            Count: deposits.Count,
            CurrencyCode: deposits[^1].Currency);
    }

    public async Task SetIsTranslatorOn(Guid leadStateId, bool? isInputTranslatorOn, bool? isOutputTranslatorOn, CancellationToken ct)
    {
        if (isInputTranslatorOn is null && isOutputTranslatorOn is null)
            return;

        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);

        var updates = new List<UpdateDefinition<FunnelLeadState>>
        {
            Builders<FunnelLeadState>.Update.Inc(x => x.Version, 1)
        };
        if (isInputTranslatorOn.HasValue)
            updates.Add(Builders<FunnelLeadState>.Update.Set(x => x.IsInputTranslatorOn, isInputTranslatorOn.Value));
        if (isOutputTranslatorOn.HasValue)
            updates.Add(Builders<FunnelLeadState>.Update.Set(x => x.IsOutputTranslatorOn, isOutputTranslatorOn.Value));

        var update = Builders<FunnelLeadState>.Update.Combine(updates);

        await InTransaction(async session =>
        {
            var updated = await collection.FindOneAndUpdateAsync(
                session, filter, update,
                new FindOneAndUpdateOptions<FunnelLeadState> { ReturnDocument = ReturnDocument.After },
                ct);

            if (updated is null) throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");

            await outbox.InsertOneAsync(
                session,
                LeadStateOutboxDocument.FromState<LeadTranslatorChangedOutboxDocument>(updated),
                cancellationToken: ct);
        }, ct);
    }

    public async Task UpdateActionStatus(Guid leadStateId, Guid nodeId, Guid actionId, ActionStatus status, CancellationToken ct, string? errorMessage = null)
    {
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);

        var update = Builders<FunnelLeadState>.Update
            .Set("statesLog.$[state].actions.$[action].status", status.ToString())
            .Set("statesLog.$[state].actions.$[action].timeStamp", DateTime.UtcNow)
            .Set("statesLog.$[state].actions.$[action].errorMessage", errorMessage);

        var arrayFilters = new List<ArrayFilterDefinition>
        {
            new BsonDocumentArrayFilterDefinition<FunnelLeadState>(
                new BsonDocument
                {
                    { "state.nodeId", new BsonBinaryData(nodeId, GuidRepresentation.Standard) },
                    { "state.leftAt", BsonNull.Value }
                }),
            new BsonDocumentArrayFilterDefinition<FunnelLeadState>(
                new BsonDocument
                {
                    { "action.actionId", new BsonBinaryData(actionId, GuidRepresentation.Standard) }
                })
        };

        await collection.UpdateOneAsync(filter, update, new UpdateOptions { ArrayFilters = arrayFilters }, ct);
    }

    public async Task MarkPushCompleted(Guid leadStateId, Guid pushId, CancellationToken ct)
    {
        var filter = Builders<FunnelLeadState>.Filter.Eq(x => x.Id, leadStateId);
        var update = Builders<FunnelLeadState>.Update.AddToSet(x => x.Pushes, pushId);

        await collection.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    public async Task Delete(Guid leadStateId, CancellationToken ct)
    {
        var result = await collection.DeleteOneAsync(x => x.Id == leadStateId, ct);

        if (result.DeletedCount == 0)
            throw new KeyNotFoundException($"Lead state '{leadStateId}' not found.");
    }

    public async Task DeleteByLeadId(Guid tenantId, string leadId, CancellationToken ct)
    {
        await collection.DeleteManyAsync(x => x.TenantId == tenantId && x.LeadId == leadId, ct);
    }

    public async Task<int> DeleteMigratedBatch(Guid tenantId, Guid botId, int limit, CancellationToken ct = default)
    {
        var filter = Builders<FunnelLeadState>.Filter.And(
            Builders<FunnelLeadState>.Filter.Eq(x => x.TenantId, tenantId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.BotId, botId),
            Builders<FunnelLeadState>.Filter.Eq(x => x.MigrationFrom, MigrationFrom.Chatterfy));

        var batch = await collection
            .Find(filter)
            .Project(x => new { x.Id, x.LeadId })
            .Limit(limit)
            .ToListAsync(ct);

        if (batch.Count == 0)
            return 0;

        var stateIds = batch.Select(b => b.Id).ToList();
        var leadIds = batch.Select(b => b.LeadId).Distinct().ToList();

        // Мигрированный лид входит в воронку без action/push-тасков (см. EnterFunnel: isMigrated
        // не создаёт задачи текущей ноды) — эти удаления обычно no-op, но подчищаем на случай,
        // если лид уже получил реальную активность до отката.
        await actionTasks.DeleteManyAsync(Builders<ActionTaskDocument>.Filter.In(x => x.LeadStateId, stateIds), ct);
        await pushTasks.DeleteManyAsync(Builders<PushTaskDocument>.Filter.In(x => x.LeadStateId, stateIds), ct);

        // leadId мигрированного лида либо новый (никогда не существовал), либо уже проверен на
        // коллизию при импорте в campaigns (LeadMigrationService.CreateMissing) — принадлежит тому
        // же globalId, так что здесь безопасно чистить lead_events по нему целиком, без риска
        // задеть чужого лида с тем же leadId.
        await leadEvents.DeleteManyAsync(Builders<LeadEventBaseDocument>.Filter.And(
            Builders<LeadEventBaseDocument>.Filter.Eq(x => x.TenantId, tenantId),
            Builders<LeadEventBaseDocument>.Filter.In(x => x.LeadId, leadIds)), ct);

        var result = await collection.DeleteManyAsync(
            Builders<FunnelLeadState>.Filter.In(x => x.Id, stateIds), ct);

        return (int)result.DeletedCount;
    }
    #endregion

    #region private
    // WithTransactionAsync сам повторяет транзакцию при TransientTransactionError
    // (например, WriteConflict при конкурентной записи в тот же документ),
    // поэтому action может выполниться несколько раз до успешного коммита.
    private async Task InTransaction(Func<IClientSessionHandle, Task> action, CancellationToken ct)
    {
        using var session = await collection.Database.Client.StartSessionAsync(cancellationToken: ct);

        await session.WithTransactionAsync(async (s, _) =>
        {
            await action(s);
            return true;
        }, cancellationToken: ct);
    }

    private async Task<T> InTransaction<T>(Func<IClientSessionHandle, Task<T>> action, CancellationToken ct)
    {
        using var session = await collection.Database.Client.StartSessionAsync(cancellationToken: ct);

        return await session.WithTransactionAsync(async (s, _) => await action(s), cancellationToken: ct);
    }
    #endregion
}
