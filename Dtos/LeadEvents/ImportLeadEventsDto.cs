using states.Services.LeadEventsService.Application;

namespace states.Dtos.LeadEvents
{
    /// <summary>
    /// Пачка исторических событий лида, перенесённых из внешнего сервиса (см. migrator).
    /// TenantId/SpaceId общие для всей пачки.
    /// </summary>
    public sealed record ImportLeadEventsRequestDto(
        Guid TenantId,
        Guid SpaceId,
        IReadOnlyList<ImportLeadEventItemDto> Items);

    /// <summary>
    /// Type ограничен тем, что реально можно записать (см. LeadEventsApplicationService.BuildDocument):
    /// события трекера — Registration/Sale/Resale/Commission/WithdrawPending/WithdrawFailed/
    /// WithdrawSucceeded. Остальные значения LeadEventTypes (события нашего бота) для импорта не
    /// поддержаны и пропускаются. Amount — сумма депозита (Sale/Resale), комиссии (Commission) или
    /// вывода (Withdraw*); CurrencyCode — валюта суммы, для Registration — валюта аккаунта.
    /// Для прочих типов оба поля игнорируются.
    /// </summary>
    public sealed record ImportLeadEventItemDto(
        string LeadId,
        Guid ExternalEventId,
        LeadEventTypes Type,
        DateTime OccurredAt,
        decimal Amount,
        string? CurrencyCode);

    public sealed record ImportLeadEventsResultDto(
        int Imported,

        // Дубли (повторный/резюмированный прогон миграции) — см. уникальный индекс (tenantId, eventId).
        int NotImported,

        // Type не входит в поддерживаемый для импорта набор.
        int Skipped);
}
