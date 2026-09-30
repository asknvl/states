namespace states.Services.Events.Producer.Payloads.LeadState
{
    /// <summary>Смена статуса лида; сам статус — в проекции базы.</summary>
    public record LeadStatusChangedPayload(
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
