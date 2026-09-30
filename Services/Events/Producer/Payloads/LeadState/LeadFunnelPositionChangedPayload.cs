namespace states.Services.Events.Producer.Payloads.LeadState
{
    /// <summary>Перемещение лида по воронке; воронка/флоу/нода и статус — в проекции базы.</summary>
    public record LeadFunnelPositionChangedPayload(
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
