using states.Dtos.Funnels;
using states.Mongo.Documents;
using states.Services.FunnelService.Application;
using states.Services.LeadService;

namespace states.Mongo.Repositories;

public interface ILeadStateRepository
{
    Task<FunnelLeadState> CreateLeadState(FunnelLeadState state, CancellationToken ct);
    Task<FunnelLeadState> GetLeadState(Guid leadStateId, CancellationToken ct);

    // Только статус лида (проекция, без остального документа) — воркеры сверяются с ним перед
    // каждым выполнением таски, полное чтение там не нужно. null — лид уже удалён.
    Task<LeadFunnelStatus?> GetStatus(Guid leadStateId, CancellationToken ct);
    Task<FunnelLeadState?> GetLeadStateByChatId(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct);
    Task<FunnelLeadState?> GetLeadStateByChatId(Guid tenantId, Guid chatId, CancellationToken ct);
    Task<FunnelLeadState?> ClaimWaitingLeadByChatId(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct);
    Task<List<FunnelLeadState>> GetLeadStatesByLeadId(Guid tenantId, string leadId, CancellationToken ct);

    // Дополняет postbackParameters во всех FunnelLeadState с данным leadId (их может быть несколько,
    // если кампания ведёт лида через несколько ботов) значениями из очередного постбека.
    Task MergePostbackParameters(Guid tenantId, string leadId, Dictionary<string, string> parameters, CancellationToken ct);

    // Пересчитывает депозитные агрегаты (total/first/last/count/currency) из лога leadEvents
    // (SALE/RESALE) и проставляет их во все FunnelLeadState с данным leadId. Вызывается после
    // записи очередного депозитного события. Возвращает актуальный DepositCount (null, если
    // депозитных событий не найдено) — вызывающий код не должен полагаться на старое значение,
    // прочитанное из lead state до пересчёта.
    Task<int?> RecalculateDeposits(Guid tenantId, string leadId, CancellationToken ct);

    // Уникальные (tenantId, leadId) всех лидов, у которых есть депозиты — для разового бэкфилла
    // депозитов в tgengine (переотправка событий через RecalculateDeposits).
    Task<IReadOnlyList<(Guid TenantId, string LeadId)>> GetLeadIdsWithDeposits(CancellationToken ct);
    //Task MoveToNode(Guid leadStateId, Guid edgeId, Guid nextNodeId, List<ActionStatusEntry> actions, CancellationToken ct);

    Task SetLeadFunnelPosition(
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
        CancellationToken ct);

    Task UpdateActionStatus(Guid leadStateId, Guid nodeId, Guid actionId, ActionStatus status, CancellationToken ct, string? errorMessage = null);
    Task MarkPushCompleted(Guid leadStateId, Guid pushId, CancellationToken ct);
    Task UpdateTag(Guid leadStateId, TagOperation operation, Tag tagId, Tag replacementTag, CancellationToken ct);    
    Task UpdateLeadStateStatus(Guid leadStateId, LeadFunnelStatus status, CancellationToken ct);

    // Возвращает лида в Waiting, только если он всё ещё стоит на ноде nodeId со статусом Nothing.
    // Если лид уже переведён на другую ноду (или статус сменили на Manual/Error/Blocked) — ничего не пишет.
    Task TrySetWaitingIfStillOnNode(Guid leadStateId, Guid nodeId, CancellationToken ct);
    Task SetIsTranslatorOn(Guid leadStateId, bool? isInputTranslatorOn, bool? isOutputTranslatorOn, CancellationToken ct);

    Task SaveTags(Guid leadStateId, List<Tag> tags, CancellationToken ct);

    // Привязка лида к кампании (масс-действие bindCampaign). Гвард прямо в фильтре:
    // применяется, только если кампании у стейта ещё нет — false означает «уже привязан»
    // (цель засчитывается как Skipped), гонка двух джобов исключена на уровне БД.
    // Транзакция: $set campaign/source + $inc version + campaign-changed событие в outbox.
    Task<bool> TryBindCampaign(
        Guid leadStateId,
        Guid campaignId,
        string? campaignName,
        string? sourceId,
        string? sourceName,
        CancellationToken ct);

    // Атомарное точечное изменение тегов (масс-действия): снять removeTagIds и поставить
    // addTags одним изменением — одна версия, одно событие, одна строка истории. Если менять
    // нечего (ни одного снимаемого нет И все добавляемые уже стоят) — false, без версии и
    // без события: на 100к целей холостые события засорили бы outbox и истории чатов.
    Task<bool> ChangeTags(
        Guid leadStateId,
        IReadOnlyCollection<Guid> removeTagIds,
        IReadOnlyCollection<Tag> addTags,
        CancellationToken ct);
    Task UpdateLeadStateStatusByChatId(Guid chatId, LeadFunnelStatus status, CancellationToken ct);

    // Атомарно помечает первый контакт лида (FirstContactAt == null → now). Возвращает обновлённый
    // документ только при первом вызове; если контакт уже был или лид не найден — null.
    Task<FunnelLeadState?> TryMarkFirstContact(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct);

    // Проставляет LastIncomingAt всем стейтам чата (UpdateMany — на случай нескольких стейтов
    // с одним chatId). Вызывается на каждый message signal до захвата лида.
    Task SetLastIncomingAt(Guid tenantId, Guid botId, Guid chatId, DateTime at, CancellationToken ct);

    // Чат может числиться в нескольких lead states (повторные входы в воронки) —
    // блокировка/разблокировка обрабатывает все; возвращаются реально изменённые.
    // MarkBlockedByChatId/UnblockByChatId — Lead-блок (лид сам заблокировал бота,
    // снимается его же входящим сообщением); Manually-варианты — операторский блок
    // (BlockedBy=Operator), который входящее не снимает.
    Task<List<FunnelLeadState>> MarkBlockedByChatId(Guid chatId, CancellationToken ct);
    Task<List<FunnelLeadState>> UnblockByChatId(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct);
    Task<List<FunnelLeadState>> MarkBlockedManuallyByChatId(Guid chatId, CancellationToken ct);
    Task<List<FunnelLeadState>> UnblockManuallyByChatId(Guid chatId, Guid targetLeadStateId, LeadFunnelStatus targetStatus, CancellationToken ct);
    Task ResetCurrentNodeActions(Guid leadStateId, List<ActionStatusEntry> actions, CancellationToken ct);

    Task<bool> AreAllActionsFinished(Guid leadStateId, Guid nodeId, CancellationToken ct);
    Task Delete(Guid leadStateId, CancellationToken ct);

    /// <summary>Удаляет все состояния лида (во всех ботах). Повторный вызов безвреден.</summary>
    Task DeleteByLeadId(Guid tenantId, string leadId, CancellationToken ct);

    /// <summary>
    /// Полный откат проактивной миграции: удаляет одну пачку (до limit) FunnelLeadState с
    /// MigrationFrom=Chatterfy по (tenantId, botId) вместе с их action/push-тасками и
    /// lead-событиями. Пачками, а не одним запросом на весь bot — тот же принцип, что и в
    /// tgengine/campaigns (см. ChatMigrationApplicationService/LeadMigrationService.DeleteMigrated).
    /// Возвращает число удалённых lead-states — 0 значит мигрированных лидов больше не осталось.
    /// </summary>
    Task<int> DeleteMigratedBatch(Guid tenantId, Guid botId, int limit, CancellationToken ct = default);
}
