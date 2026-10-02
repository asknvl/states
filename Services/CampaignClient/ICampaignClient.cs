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
}
