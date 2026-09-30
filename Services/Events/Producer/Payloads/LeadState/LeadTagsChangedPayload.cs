using states.Dtos.Funnels;
using states.Services.FunnelService.Application;

namespace states.Services.Events.Producer.Payloads.LeadState
{
    /// <summary>
    /// Изменение тегов лида. Итоговый список — в проекции базы (Tags); Operation/Tag описывают,
    /// что именно сделали — только для текста системного сообщения у потребителя.
    /// </summary>
    public record LeadTagsChangedPayload(
        Guid TenantId,
        Guid SpaceId,
        Guid BotId,
        Guid ChatId,
        string LeadId,
        long Version,
        TagOperation Operation,
        Tag? Tag
    ) : LeadStateChangeEventPayloadBase(
            TenantId: TenantId,
            SpaceId: SpaceId,
            BotId: BotId,
            ChatId: ChatId,
            LeadId: LeadId,
            Version: Version);
}
