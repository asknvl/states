namespace states.Services.Events.Producer.Payloads.LeadState
{
    /// <summary>
    /// Лид привязан к кампании (массовое действие bindCampaign). Кампания/источник — в проекции
    /// базы, как и у всех lead.*-событий; тип нужен потребителю для текста системного сообщения.
    /// </summary>
    public record LeadCampaignChangedPayload(
        Guid TenantId,
        Guid SpaceId,
        Guid BotId,
        Guid ChatId,
        string LeadId,
        long Version
    ) : LeadStateChangeEventPayloadBase(
            TenantId: TenantId,
            SpaceId: SpaceId,
            BotId: BotId,
            ChatId: ChatId,
            LeadId: LeadId,
            Version: Version);
}
