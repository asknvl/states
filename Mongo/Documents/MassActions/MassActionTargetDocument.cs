using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace states.Mongo.Documents.MassActions;

public enum MassActionTargetStatus
{
    Pending,
    InProgress,
    Succeeded,
    Unchanged,
    Skipped,
    Failed
}

/// <summary>
/// Цель массового действия: один документ на чат. Единица работы и единица клейма —
/// любой инстанс забирает цель атомарным FindOneAndUpdate Pending→InProgress+claimedAt,
/// выполняет действие и помечает результат условным апдейтом (гвард по InProgress, чтобы
/// переигранная после reclaim цель посчиталась в прогрессе один раз). Зависшие InProgress
/// возвращаются в Pending по таймауту claimedAt — lease с продлением не нужен, работа
/// короткая (принцип outbox TakeNext / action_tasks).
/// </summary>
public class MassActionTargetDocument
{
    [BsonId]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Id { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("tenantId")]
    public Guid TenantId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("jobId")]
    public Guid JobId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("chatId")]
    public Guid ChatId { get; set; }

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public MassActionTargetStatus Status { get; set; } = MassActionTargetStatus.Pending;

    [BsonElement("claimedAt")]
    [BsonIgnoreIfNull]
    public DateTime? ClaimedAt { get; set; }

    [BsonElement("processedAt")]
    [BsonIgnoreIfNull]
    public DateTime? ProcessedAt { get; set; }

    [BsonElement("error")]
    [BsonIgnoreIfNull]
    public string? Error { get; set; }

    // TTL-якорь (90 дней, см. MongoBootstrapper): по createdAt, а не processedAt, чтобы
    // уходили и осиротевшие цели упавшего создания, которых никто не обработает.
    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; }
}
