using MongoDB.Driver;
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

        // Чат без lead state пропускаем: синтетический Manual-лид (как делает PATCH-ручка)
        // на массовой выборке наплодил бы десятки тысяч пустых стейтов.
        if (leadState is null)
            return MassActionTargetStatus.Skipped;

        var changes = job.Changes;

        // Привязка к кампании работает только по «свободным» лидам: уже привязанный к
        // какой-либо кампании пропускается целиком, остальные части действия к нему
        // тоже не применяются (решение: перепривязки нет).
        if (changes.Move is BindCampaignMoveDocument && leadState.CampaignId != null)
            return MassActionTargetStatus.Skipped;

        var changed = false;

        changed |= await ApplyMove(job.TenantId, changes.Move, leadState, ct);

        if (changes.Status is { } status)
        {
            // Заблокированный лид (лидом или оператором) остаётся Blocked: массовая смена
            // статуса его не трогает. Снятие блокировки — только осознанное действие по
            // конкретному лиду (PATCH-ручка), иначе массовый Manual молча разблокировал бы
            // лида, а для операторского блока — ещё и в Telegram у юзербота.
            if (leadState.Status == LeadFunnelStatus.Blocked)
            {
                logger.LogInformation(
                    "Mass action {JobId}: status change to {Status} skipped for blocked lead {LeadStateId}",
                    job.Id, status, leadState.Id);
            }
            // После движения статус лида уже сменила нода — сверять с прочитанным до
            // движения стейтом нельзя, применяем безусловно (семантика PATCH: явный
            // статус перекрывает статус ноды). Без движения — обычный no-op-гвард.
            else if (changed || leadState.Status != status)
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
        var result = await campaignClient.BindLead(tenantId, bind.CampaignId, leadState.LeadId, bind.Flow, ct);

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
