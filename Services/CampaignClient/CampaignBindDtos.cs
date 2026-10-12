namespace states.Services.CampaignService;

/// <summary>
/// Срез кампании для привязки лидов (GET /campaigns/{id} в campaigns; лишние поля
/// ответа игнорируются при десериализации): имя + точки входа обоих флоу.
/// </summary>
public sealed record CampaignBindInfoDto(
    Guid Id,
    Guid SpaceId,
    string Name,
    CampaignFunnelEntryDto? PaidFunnelEntry,
    CampaignFunnelEntryDto? OrganicFunnelEntry);

public sealed record CampaignFunnelEntryDto(
    Guid FunnelId,
    Guid FlowId,
    Guid NodeId);

public enum BindLeadStatus
{
    /// <summary>Лид зарегистрирован в кампании (попадёт в подписки и статистику).</summary>
    Bound,

    /// <summary>У этого человека уже есть лид в этой кампании — повтор безвреден (идемпотентность reclaim'а).</summary>
    AlreadyBound,

    /// <summary>campaigns не знает такой leadId (лид рождён вне campaigns: синтетика, старая миграция).</summary>
    UnknownLead
}

/// <summary>LeadId заполнен при Bound/AlreadyBound — по нему states создаёт lead state чату без лида.</summary>
public sealed record BindLeadResultDto(
    BindLeadStatus Status,
    string? LeadId = null);
