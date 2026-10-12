using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using states.Dtos.Funnels;
using states.Services.Events.Producer.Payloads.Conversions;
using states.Services.FunnelService.Application;
using states.Services.LeadService;

namespace states.Mongo.Documents.Outbox;

[BsonDiscriminator(RootClass = true)]
[BsonKnownTypes(
    typeof(LeadStateCreatedOutboxDocument),
    typeof(LeadStatusChangedOutboxDocument),
    typeof(LeadFunnelPositionChangedOutboxDocument),
    typeof(LeadTagChangedOutboxDocument),
    typeof(LeadTranslatorChangedOutboxDocument),
    typeof(LeadPostbackParametersChangedOutboxDocument),
    typeof(LeadDepositChangedOutboxDocument),
    typeof(LeadCampaignChangedOutboxDocument),
    typeof(LeadConversionOutboxDocument))]
public abstract class OutboxDocument
{
    [BsonId]
    public Guid Id { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; }

    // null = unclaimed; set = claimed; set > timeout ago = re-claimable
    [BsonElement("claimedAt")]
    public DateTime? ClaimedAt { get; set; }

    [BsonElement("tenantId")]
    public Guid TenantId { get; set; }

    [BsonElement("spaceId")]
    public Guid SpaceId { get; set; }

    [BsonElement("botId")]
    public Guid BotId { get; set; }

    [BsonElement("chatId")]
    public Guid ChatId { get; set; }

    [BsonElement("leadId")]
    public string LeadId { get; set; } = default!;

    [BsonElement("version")]
    public long Version { get; set; }
}

/// <summary>
/// База lead.*-событий. Несёт ПОЛНУЮ проекцию лида (то, что tgengine держит в lead_infos +
/// lead_tags) на момент Version — снимается с документа, который транзакция вернула после
/// мутации. Тип наследника определяет только текст системного сообщения и специфичные поля.
/// События одного чата outbox-воркер публикует строго по Version (см. OutboxWorkerService);
/// полная проекция — страховка на случай, когда порядок всё же нарушен (запоздалый дубль после
/// перехвата захвата, ручное переигрывание топика): потребитель применяет её целиком по правилу
/// «победила максимальная версия», и устаревшее событие просто отбрасывается.
/// </summary>
public abstract class LeadStateOutboxDocument : OutboxDocument
{
    [BsonElement("funnelId")]
    public Guid? FunnelId { get; set; }

    [BsonElement("funnelName")]
    public string? FunnelName { get; set; }

    [BsonElement("flowId")]
    public Guid? FlowId { get; set; }

    [BsonElement("flowName")]
    public string? FlowName { get; set; }

    [BsonElement("nodeId")]
    public Guid? NodeId { get; set; }

    [BsonElement("nodeLabel")]
    public string? NodeLabel { get; set; }

    // Фактический статус документа: у заблокированного лида, перемещённого по воронке
    // с preserveBlocked, здесь Blocked (целевой статус лежит в PreBlockStatus).
    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public LeadFunnelStatus Status { get; set; }

    [BsonElement("isInputTranslatorOn")]
    public bool IsInputTranslatorOn { get; set; }

    [BsonElement("isOutputTranslatorOn")]
    public bool IsOutputTranslatorOn { get; set; }

    [BsonElement("photoRecognition")]
    [BsonRepresentation(BsonType.String)]
    public RecognitionType PhotoRecognition { get; set; } = RecognitionType.Skip;

    [BsonElement("videoRecognition")]
    [BsonRepresentation(BsonType.String)]
    public RecognitionType VideoRecognition { get; set; } = RecognitionType.Skip;

    [BsonElement("voiceRecognition")]
    [BsonRepresentation(BsonType.String)]
    public RecognitionType VoiceRecognition { get; set; } = RecognitionType.Skip;

    [BsonElement("tags")]
    public List<TagDocument> Tags { get; set; } = [];

    // Кампания/источник — часть проекции lead_infos: раньше ехали только в created-событии
    // (атрибуция происходила ровно один раз), с появлением массовой привязки к кампании
    // стали изменяемыми — как и остальные поля базы, едут в каждом событии и применяются
    // полным снапшотом. BSON-имена прежние — старые created-документы читаются как есть.
    [BsonElement("campaignId")]
    public Guid? CampaignId { get; set; }

    [BsonElement("campaignName")]
    public string? CampaignName { get; set; }

    [BsonElement("sourceId")]
    public string? SourceId { get; set; }

    [BsonElement("sourceName")]
    public string? SourceName { get; set; }

    /// <summary>
    /// Документ события с идентичностью и полной проекцией из состояния лида после мутации.
    /// Специфичные поля наследника вызывающий проставляет сам.
    /// </summary>
    public static T FromState<T>(FunnelLeadState state) where T : LeadStateOutboxDocument, new() => new()
    {
        Id = Guid.CreateVersion7(),
        CreatedAt = DateTime.UtcNow,
        TenantId = state.TenantId,
        SpaceId = state.SpaceId,
        BotId = state.BotId,
        ChatId = state.ChatId,
        LeadId = state.LeadId,
        Version = state.Version,
        FunnelId = state.FunnelId,
        FunnelName = state.FunnelName,
        FlowId = state.FlowId,
        FlowName = state.FlowName,
        NodeId = state.NodeId,
        NodeLabel = state.NodeLabel,
        Status = state.Status,
        IsInputTranslatorOn = state.IsInputTranslatorOn,
        IsOutputTranslatorOn = state.IsOutputTranslatorOn,
        PhotoRecognition = state.PhotoRecognition,
        VideoRecognition = state.VideoRecognition,
        VoiceRecognition = state.VoiceRecognition,
        Tags = state.Tags ?? [],
        CampaignId = state.CampaignId,
        CampaignName = state.CampaignName,
        SourceId = state.SourceId,
        SourceName = state.SourceName
    };
}

public sealed class LeadStateCreatedOutboxDocument : LeadStateOutboxDocument
{
    // Начальные postback-параметры лида (обычно custom fields миграции) — едут внутри
    // created-события, а не отдельным LeadPostbackParametersChanged (см. CreateLeadState).
    [BsonElement("postbackParameters")]
    public Dictionary<string, string> PostbackParameters { get; set; } = [];

    // Рекламные параметры атрибуции лида — тоже внутри created-события: атрибуция
    // происходит ровно один раз, при входе в воронку, отдельного changed-события нет.
    [BsonElement("adParameters")]
    public Dictionary<string, string> AdParameters { get; set; } = [];
}

public sealed class LeadStatusChangedOutboxDocument : LeadStateOutboxDocument
{
}

public sealed class LeadFunnelPositionChangedOutboxDocument : LeadStateOutboxDocument
{
}

public sealed class LeadTagChangedOutboxDocument : LeadStateOutboxDocument
{
    // Что именно сделали с тегами — только для текста системного сообщения у потребителя;
    // итоговый список тегов — в Tags базы.
    [BsonRepresentation(BsonType.String)]
    public TagOperation Operation { get; set; }
    public TagDocument? Tag { get; set; }
}

public sealed class LeadTranslatorChangedOutboxDocument : LeadStateOutboxDocument
{
}

public sealed class LeadPostbackParametersChangedOutboxDocument : LeadStateOutboxDocument
{
    [BsonElement("postbackParameters")]
    public Dictionary<string, string> PostbackParameters { get; set; } = [];
}

/// <summary>
/// Лид привязан к кампании (массовое действие bindCampaign): campaign/source уже в базовой
/// проекции, маркер нужен потребителю только для текста системного сообщения.
/// </summary>
public sealed class LeadCampaignChangedOutboxDocument : LeadStateOutboxDocument
{
}

public sealed class LeadDepositChangedOutboxDocument : LeadStateOutboxDocument
{
    [BsonElement("totalDepositAmount")]
    public decimal TotalDepositAmount { get; set; }

    [BsonElement("firstDepositAmount")]
    public decimal FirstDepositAmount { get; set; }

    [BsonElement("lastDepositAmount")]
    public decimal LastDepositAmount { get; set; }

    [BsonElement("depositCount")]
    public int DepositCount { get; set; }

    [BsonElement("currencyCode")]
    public string CurrencyCode { get; set; } = string.Empty;
}

/// <summary>
/// Конверсия лида для ФБ-пайплайна (топик lead-conversion-events, консюмер — campaigns).
/// Id документа = детерминированный id конверсии (EventId постбэка в трекере / Id лид-стейта
/// для контакта) — повторная постановка при переигрывании обработчика отбивается по _id.
/// Version для конверсий смысла не имеет, остаётся 0.
/// </summary>
public sealed class LeadConversionOutboxDocument : OutboxDocument
{
    [BsonElement("conversionType")]
    [BsonRepresentation(BsonType.String)]
    public LeadConversionType ConversionType { get; set; }

    [BsonElement("campaignId")]
    public Guid CampaignId { get; set; }

    // Момент конверсии (ReceivedAt постбэка / FirstContactAt), а не постановки в очередь
    [BsonElement("occurredAt")]
    public DateTime OccurredAt { get; set; }

    [BsonElement("amount")]
    public decimal? Amount { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }
}
