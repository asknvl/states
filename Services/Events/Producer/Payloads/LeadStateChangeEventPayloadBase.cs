using states.Dtos.Funnels;
using states.Services.FunnelService.Application;
using states.Services.LeadService;

namespace states.Services.Events.Producer.Payloads
{
    /// <summary>
    /// База lead.*-событий: идентичность + ПОЛНАЯ проекция лида (lead_infos + lead_tags у tgengine)
    /// на момент Version. Потребитель применяет проекцию целиком по правилу «победила максимальная
    /// версия», тип события влияет только на текст системного сообщения и специфичные поля.
    /// Поля проекции — обычные свойства, а не позиционные параметры: их заполняет один общий
    /// хелпер из outbox-документа, а наследники несут только своё.
    /// </summary>
    public record LeadStateChangeEventPayloadBase(
            Guid TenantId,
            Guid SpaceId,
            Guid BotId,
            Guid ChatId,
            string LeadId,
            long Version)
    {
        public Guid? FunnelId { get; set; }
        public string? FunnelName { get; set; }
        public Guid? FlowId { get; set; }
        public string? FlowName { get; set; }
        public Guid? NodeId { get; set; }
        public string? NodeLabel { get; set; }

        // Фактический статус лида (у заблокированного — Blocked, даже если его двигали по воронке).
        public LeadFunnelStatus Status { get; set; }

        public bool IsInputTranslatorOn { get; set; }
        public bool IsOutputTranslatorOn { get; set; }

        public RecognitionType PhotoRecognition { get; set; } = RecognitionType.Skip;
        public RecognitionType VideoRecognition { get; set; } = RecognitionType.Skip;
        public RecognitionType VoiceRecognition { get; set; } = RecognitionType.Skip;

        public List<Tag> Tags { get; set; } = [];

        // Кампания/источник: раньше ехали только в created-событии (атрибуция один раз при
        // входе), с массовой привязкой к кампании стали изменяемыми — часть полной проекции.
        // JSON-имена прежние (campaignId/...): для потребителя контракт created не изменился.
        public Guid? CampaignId { get; set; }
        public string? CampaignName { get; set; }
        public string? SourceId { get; set; }
        public string? SourceName { get; set; }
    }
}
