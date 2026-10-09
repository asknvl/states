using states.Services.Events.Consumers.LeadPostbackEvents;

namespace states.Services.CampaignService;

public interface ICampaignClient
{
    /// <summary>
    /// Returns the funnel entry point configured for the given bot,
    /// or null if no active campaign is found. spaceId — спейс бота: campaigns
    /// кладёт его на лида и в статистику.
    /// </summary>
    Task<FunnelEntryPoint> GetFunnelEntryPoint(
        Guid tenantId,
        Guid botId,
        Guid globalId,
        Guid spaceId,
        string? startParameter,
        CancellationToken ct);

    /// <summary>
    /// Returns the funnel entry point configured as an auto action for the given
    /// campaign and postback event type, or null if no such auto action is configured.
    /// </summary>
    Task<EntryPointDto?> GetAutoActionEntryPoint(
        Guid tenantId,
        Guid campaignId,
        PostbackEventType postbackEventType,
        int depositCount,
        CancellationToken ct);

    /// <summary>
    /// Кампания для привязки лидов (масс-действие bindCampaign): имя + точки входа
    /// Paid/Organic. null — не найдена или удалена (campaigns отдаёт её с Alive-фильтром).
    /// </summary>
    Task<CampaignBindInfoDto?> GetCampaignBindInfo(Guid tenantId, Guid campaignId, CancellationToken ct);

    /// <summary>
    /// Регистрирует лида в кампании (статистика/подписки campaigns). Человек задаётся одним
    /// из способов: leadId (states-лид существует) либо globalId+botId (чат без lead state —
    /// campaigns переиспользует или заводит своего лида и возвращает его leadId).
    /// Идемпотентен: повтор по уже привязанному — AlreadyBound.
    /// </summary>
    Task<BindLeadResultDto> BindLead(
        Guid tenantId,
        Guid campaignId,
        CampaignBindTrafficType trafficType,
        string? leadId,
        Guid? globalId,
        Guid? botId,
        CancellationToken ct);
}

/// <summary>Какой флоу кампании получает привязанный лид (выбирает оператор в UI).</summary>
public enum CampaignBindTrafficType
{
    Paid,
    Organic
}
