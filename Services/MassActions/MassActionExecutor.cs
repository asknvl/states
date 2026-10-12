using MongoDB.Driver;
using states.Dtos.Leads;
using states.Mongo.Documents;
using states.Mongo.Documents.MassActions;
using states.Mongo.Repositories;
using states.Services.CampaignService;
using states.Services.LeadService;
using states.Services.TgEngineService;

namespace states.Services.MassActions;

public interface IMassActionExecutor
{
    /// <summary>
    /// Применяет изменения задания к одной цели. Возвращает терминальный исход
    /// (Succeeded / Unchanged / Skipped); любое исключение воркер превращает в Failed.
    /// Повтор после reclaim безвреден: каждая часть либо идемпотентна, либо no-op'ится.
    /// </summary>
    Task<MassActionTargetStatus> Execute(MassActionJobDocument job, MassActionTargetDocument target, CancellationToken ct);
}

/// <summary>
/// Исполнение — только существующими путями мутаций лида (LeadProgressionService /
/// LeadStateRepository): инварианты (отмена pending-тасков, PreBlockStatus, statesLog,
/// транзакция мутация+outbox) остаются в одном месте, события уезжают обычным outbox.
/// </summary>
public class MassActionExecutor : IMassActionExecutor
{
    private readonly ILeadStateRepository leadStateRepository;
    private readonly ILeadProgressionService progressionService;
    private readonly ITGEngineClient tgEngineClient;
    private readonly ICampaignClient campaignClient;
    private readonly ILogger<MassActionExecutor> logger;

    public MassActionExecutor(
        ILeadStateRepository leadStateRepository,
        ILeadProgressionService progressionService,
        ITGEngineClient tgEngineClient,
        ICampaignClient campaignClient,
        ILogger<MassActionExecutor> logger)
    {
        this.leadStateRepository = leadStateRepository;
        this.progressionService = progressionService;
        this.tgEngineClient = tgEngineClient;
        this.campaignClient = campaignClient;
        this.logger = logger;
    }

    public async Task<MassActionTargetStatus> Execute(MassActionJobDocument job, MassActionTargetDocument target, CancellationToken ct)
    {
        var leadState = await leadStateRepository.GetLeadStateByChatId(job.TenantId, target.ChatId, ct);
        var changes = job.Changes;

        if (leadState is null)
        {
            // Стандартный кейс bindCampaign: трафик пришёл на бота без настроенной кампании —
            // лид не рождался вовсе. Заводим его полноценно: лид в campaigns (leadId оттуда) +
            // обычный вход в воронку выбранного флоу — дальше он неотличим от атрибутированного,
            // кроме пустых полей атрибуции (клик/источник/adParameters).
            if (changes.Move is BindCampaignMoveDocument bindForNew)
                return await BindCampaignCreatingLead(job.TenantId, bindForNew, target.ChatId, ct);

            // Остальным действиям чат без lead state пропускаем: синтетический Manual-лид
            // (как делает PATCH-ручка) на массовой выборке наплодил бы десятки тысяч пустых стейтов.
            return MassActionTargetStatus.Skipped;
        }

        // Заблокированный лид (лидом или оператором) в массовых действиях не участвует
        // целиком — ни статус, ни перемещение, ни теги, ни прочитка. Блок снимается только
        // осознанным действием по конкретному лиду (PATCH-ручка), иначе массовое задание
        // молча вернуло бы заблокированного в автоматику (а операторский блок — ещё и
        // снесло бы в Telegram у юзербота).
        if (leadState.Status == LeadFunnelStatus.Blocked)
        {
            logger.LogInformation(
                "Mass action {JobId}: lead {LeadStateId} skipped — lead is blocked (blockedBy={BlockedBy})",
                job.Id, leadState.Id, leadState.BlockedBy);

            return MassActionTargetStatus.Skipped;
        }

        // Привязка к кампании работает только по «свободным» лидам: уже привязанный к
        // какой-либо кампании пропускается целиком, остальные части действия к нему
        // тоже не применяются (решение: перепривязки нет).
        if (changes.Move is BindCampaignMoveDocument && leadState.CampaignId != null)
            return MassActionTargetStatus.Skipped;

        var changed = false;

        changed |= await ApplyMove(job.TenantId, changes.Move, leadState, ct);

        if (changes.Status is { } status)
        {
            // После движения статус лида уже сменила нода — сверять с прочитанным до
            // движения стейтом нельзя, применяем безусловно (семантика PATCH: явный
            // статус перекрывает статус ноды). Без движения — обычный no-op-гвард.
            if (changed || leadState.Status != status)
            {
                await progressionService.SetLeadStateStatus(leadState.Id, status, ct);
                changed = true;
            }
        }

        if (changes.RemoveTagIds.Count > 0 || changes.AddTags.Count > 0)
        {
            var addTags = changes.AddTags
                .Select(t => new Dtos.Funnels.Tag(t.Id, t.Name ?? string.Empty))
                .ToList();

            changed |= await leadStateRepository.ChangeTags(leadState.Id, changes.RemoveTagIds, addTags, ct);
        }

        if (changes.MarkRead)
        {
            // Прочитка — синхронный HTTP в tgengine (CRM-счётчики + Telegram-сторона у
            // юзерботов), версий лида не касается и через outbox не едет.
            await tgEngineClient.ReadChatHistory(job.TenantId, leadState.SpaceId, leadState.BotId, target.ChatId, ct);
            changed = true;
        }

        return changed ? MassActionTargetStatus.Succeeded : MassActionTargetStatus.Unchanged;
    }

    private async Task<bool> ApplyMove(Guid tenantId, MassActionMoveDocument? move, FunnelLeadState leadState, CancellationToken ct)
    {
        switch (move)
        {
            case null:
                return false;

            case SetPositionMoveDocument p:
                // Лид уже на целевой ноде — не трогаем: повторный вход перезапустил бы
                // действия ноды (для этого есть явный repeatCurrentNode)
                if (leadState.FunnelId == p.FunnelId && leadState.FlowId == p.FlowId && leadState.NodeId == p.NodeId)
                    return false;

                await SetPosition(tenantId, leadState, p.FunnelId, p.FlowId, p.NodeId, ct);
                return true;

            case RepeatCurrentNodeMoveDocument:
                // Повтор текущего степа = повторный вход в текущую ноду: pending-таски
                // отменяются, действия и пуши ноды пересоздаются и реально выполняются
                if (leadState.FunnelId is not { } funnelId
                    || leadState.FlowId is not { } flowId
                    || leadState.NodeId is not { } nodeId)
                    return false; // у лида нет позиции — повторять нечего

                await SetPosition(tenantId, leadState, funnelId, flowId, nodeId, ct);
                return true;

            case NextNodeMoveDocument:
                if (leadState.FunnelId is null || leadState.NodeId is null)
                    return false; // вне воронки — некуда переходить

                await progressionService.TransitionToNextNode(leadState.Id, ct);
                return true;

            case BindCampaignMoveDocument bind:
                return await BindCampaign(tenantId, bind, leadState, ct);

            default:
                throw new InvalidOperationException($"Unsupported mass action move: {move.GetType().Name}");
        }
    }

    // Порядок: регистрация в campaigns (статистика/подписки) → привязка в states (campaign-поля
    // + campaign-changed событие) → вход в воронку кампании (событие позиции уедет уже со свежей
    // кампанией в снапшоте). Повтор после reclaim безвреден: campaigns отвечает AlreadyBound,
    // TryBindCampaign с гвардом вернёт false, и цель закончится как Unchanged.
    private async Task<bool> BindCampaign(Guid tenantId, BindCampaignMoveDocument bind, FunnelLeadState leadState, CancellationToken ct)
    {
        var result = await campaignClient.BindLead(
            tenantId, bind.CampaignId, bind.Flow,
            leadId: leadState.LeadId, globalId: null, botId: null, ct);

        // campaigns не знает этот leadId (лид рождён вне campaigns: синтетика PATCH-ручки,
        // старая миграция) — без регистрации не было бы ни статистики, ни атрибуции
        // постбэков, поэтому честный Failed с кодом, а не тихая полупривязка
        if (result.Status == BindLeadStatus.UnknownLead)
            throw new InvalidOperationException(
                $"LEAD_UNKNOWN_TO_CAMPAIGNS: lead '{leadState.LeadId}' is not known to the campaigns service");

        // Источник не ставим: лид пришёл не по ссылке кампании, клика у него нет
        var bound = await leadStateRepository.TryBindCampaign(
            leadState.Id, bind.CampaignId, bind.CampaignName, sourceId: null, sourceName: null, ct);

        if (!bound)
            return false; // гонка: кампания появилась между чтением стейта и записью

        await SetPosition(tenantId, leadState, bind.FunnelId, bind.FlowId, bind.NodeId, ct);
        return true;
    }

    // Чат без lead state: лид заводится с нуля — campaigns создаёт (или переиспользует) своего
    // лида человека и отдаёт leadId, states входит в воронку выбранного флоу обычным EnterFunnel —
    // тот же путь, что при живом входе: created-событие с кампанией, таски entry-ноды, статус от
    // ноды. Повтор после reclaim безвреден: lead state уже существует → цель уйдёт по обычной
    // ветке и закончится Skipped («уже привязан»).
    private async Task<MassActionTargetStatus> BindCampaignCreatingLead(
        Guid tenantId,
        BindCampaignMoveDocument bind,
        Guid chatId,
        CancellationToken ct)
    {
        var chat = await tgEngineClient.GetChatInfo(chatId, ct)
            ?? throw new InvalidOperationException(
                $"CHAT_NOT_FOUND: chat '{chatId}' no longer exists in tgengine");

        var result = await campaignClient.BindLead(
            tenantId, bind.CampaignId, bind.Flow,
            leadId: null, globalId: chat.User.GlobalId, botId: chat.BotId, ct);

        if (string.IsNullOrWhiteSpace(result.LeadId))
            throw new InvalidOperationException(
                $"CAMPAIGNS_RETURNED_NO_LEAD_ID: bind of chat '{chatId}' returned status {result.Status} without a leadId");

        await progressionService.EnterFunnel(new EnterFunnelRequest(
            TenantId: tenantId,
            SpaceId: chat.SpaceId,
            BotId: chat.BotId,
            ChatId: chatId,
            ExternalId: chat.User.ExternalId.ToString(),
            LeadId: result.LeadId,
            CampaignId: bind.CampaignId,
            CampaignName: bind.CampaignName,
            SourceId: null,
            SourceName: null,
            FunnelId: bind.FunnelId,
            FlowId: bind.FlowId,
            NodeId: bind.NodeId,
            StartParameter: null,
            MigrationFrom: null), ct);

        return MassActionTargetStatus.Succeeded;
    }

    private async Task SetPosition(Guid tenantId, FunnelLeadState leadState, Guid funnelId, Guid flowId, Guid nodeId, CancellationToken ct)
    {
        try
        {
            await progressionService.SetLeadFunnelPosition(tenantId, leadState.LeadId, funnelId, flowId, nodeId, ct);
        }
        // Уникальный (tenantId, funnelId, leadId): у лида уже есть другой стейт в целевой
        // воронке — перевести туда этот нельзя. Текст уходит в error цели для оператора.
        catch (MongoWriteException e) when (e.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new InvalidOperationException(
                $"DUPLICATE_FUNNEL_STATE: lead '{leadState.LeadId}' already has a state in funnel '{funnelId}'");
        }
        catch (MongoCommandException e) when (e.Message.Contains("E11000"))
        {
            throw new InvalidOperationException(
                $"DUPLICATE_FUNNEL_STATE: lead '{leadState.LeadId}' already has a state in funnel '{funnelId}'");
        }
    }
}
