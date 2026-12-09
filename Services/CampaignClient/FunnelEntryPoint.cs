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

/// <summary>Чем закончился вход лида для трекера (campaigns: TrackerLeadEntryOutcome).</summary>
public enum TrackerFunnelEntryOutcome
{
    /// <summary>Лид трекера: Entry — его leadId, кампания и вход в воронку.</summary>
    Lead,

    /// <summary>Вход не трекера: его обрабатывают старые кампании.</summary>
    NotTracker,

    /// <summary>
    /// Вход запрещён кампанией трекера (человек уже лид кампании в другом её боте): воронка не
    /// стартует, в старые кампании идти не нужно.
    /// </summary>
    RepeatEntryBlocked
}

/// <summary>
/// Ответ трекера на вход лида (GET /tracker/leads/entry, всегда 200). Entry заполнен только у
/// исхода Lead.
/// </summary>
public record TrackerFunnelEntryResult(TrackerFunnelEntryOutcome Outcome, FunnelEntryPoint? Entry = null);
