namespace states.Services.Events.Producer.Payloads.LeadState
{
    /// <summary>Переключение переводчика; флаги — в проекции базы.</summary>
    public record LeadTranslatorChangedPayload(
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
