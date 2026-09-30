namespace states.Services.Events.Producer.Payloads.LeadState
{
    /// <summary>
    /// Создание состояния лида. Воронка/статус/переводчик/распознавание/теги — в проекции базы.
    /// </summary>
    public record LeadStateCreatedPayload(
        Guid TenantId,
        Guid SpaceId,
        Guid BotId,
        Guid ChatId,
        string LeadId,
        long Version,
        Guid? CampaignId,
        string? CampaignName,
        string? SourceId,
        string? SourceName,

        // Начальные postback-параметры (custom fields миграции). Аддитивное поле:
        // старые консьюмеры незнакомые свойства игнорируют, null — ничего не делать.
        // Отдельный LeadPostbackParametersChanged при создании не шлётся.
        Dictionary<string, string>? PostbackParameters = null,

        // Рекламные параметры атрибуции лида (собирает campaigns, AdParametersBuilder) —
        // атрибуция происходит один раз при входе, changed-события у этого словаря нет.
        Dictionary<string, string>? AdParameters = null
    ) : LeadStateChangeEventPayloadBase(
            TenantId: TenantId,
            SpaceId: SpaceId,
            BotId: BotId,
            ChatId: ChatId,
            LeadId: LeadId,
            Version: Version);
}
