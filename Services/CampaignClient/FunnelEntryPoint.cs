using states.Services.CampaignClient;

namespace states.Services.CampaignService;

public record FunnelEntryPoint(
    string LeadId,
    Guid? CampaignId,
    string? CampaignName,
    string? SourceId,
    string? SourceName,
    Guid? FunnelId,
    Guid? FlowId,
    Guid? NodeId,
    MigrationFrom? MigrationFrom,

    // Рекламные параметры атрибуции лида. Собирает campaigns (AdParametersBuilder —
    // единственное место сборки): для клика с площадки — её параметры + start_parameter,
    // для трафика без клика (ТГ Адс, органика) — только start_parameter.
    Dictionary<string, string>? AdParameters = null
);
