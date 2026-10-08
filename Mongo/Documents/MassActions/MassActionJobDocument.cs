using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using states.Services.CampaignService;
using states.Services.LeadService;

namespace states.Mongo.Documents.MassActions;

public enum MassActionJobStatus
{
    InProgress,
    Paused,
    Completed,
    Cancelled
}

/// <summary>
/// Задание массового действия над лидами. Цели хранятся отдельно в mass_action_targets
/// (по образцу mass_push_tasks/mass_push_recipients в tgengine) — их может быть до 200к,
/// статус каждой помечается атомарно. Документ задания — метаданные, статус и счётчики
/// прогресса; воркера-владельца у задания нет, цели клеймятся по одной любым инстансом.
/// Порядок создания: цели вставляются ПЕРВЫМИ, документ задания — последним (он и есть
/// точка коммита): упал запрос до вставки задания — осиротевшие цели воркеру не видны
/// (он идёт от заданий) и уходят по TTL.
/// </summary>
public class MassActionJobDocument
{
    [BsonId]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Id { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("tenantId")]
    public Guid TenantId { get; set; }

    // Задание принадлежит спейсу (как масс-пуш): выборка целей скоупится им,
    // листинг заданий фильтруется spaceIds-скоупом доступа (пустой = весь тенант).
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("spaceId")]
    public Guid SpaceId { get; set; }

    // Боты выборки внутри спейса; пустой список = все боты спейса.
    [BsonElement("botIds")]
    public List<Guid> BotIds { get; set; } = [];

    [BsonElement("name")]
    public string Name { get; set; } = default!;

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("authorId")]
    [BsonIgnoreIfNull]
    public Guid? AuthorId { get; set; }

    [BsonElement("authorName")]
    [BsonIgnoreIfNull]
    public string? AuthorName { get; set; }

    [BsonElement("changes")]
    public MassActionChangesDocument Changes { get; set; } = new();

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public MassActionJobStatus Status { get; set; } = MassActionJobStatus.InProgress;

    [BsonElement("progress")]
    public MassActionProgress Progress { get; set; } = new();

    /// <summary>
    /// Исходный фильтр выборки как raw JSON запроса создания — только для UI (показать,
    /// по какому фильтру собрана аудитория) и возможного repeat. states его не парсит.
    /// </summary>
    [BsonElement("filter")]
    [BsonIgnoreIfNull]
    public string? Filter { get; set; }

    /// <summary>
    /// Ключ идемпотентности создания — задаёт клиент (UI генерит GUID на нажатие «Запустить»
    /// и переиспользует при ретраях того же запроса). Повторный запрос с тем же ключом
    /// возвращает уже созданное задание вместо дубля: unique partial-индекс по
    /// (tenantId, idempotencyKey), документы без ключа в индекс не попадают.
    /// </summary>
    [BsonElement("idempotencyKey")]
    [BsonIgnoreIfNull]
    public string? IdempotencyKey { get; set; }

    /// <summary>
    /// Почему воркер сейчас не выполняет цели (backpressure): "outbox" — очередь outbox
    /// отстаёт. null — задание идёт в штатном темпе. Пишется воркером только при смене.
    /// </summary>
    [BsonElement("waitingReason")]
    [BsonIgnoreIfNull]
    public string? WaitingReason { get; set; }

    /// <summary>
    /// Для Cancelled: цели задания удалены. Если сервис упал посреди удаления —
    /// воркер докатывает удаление по этому флагу (см. MassActionWorkerService).
    /// </summary>
    [BsonElement("targetsPurged")]
    public bool TargetsPurged { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; }

    [BsonElement("completedAt")]
    [BsonIgnoreIfNull]
    public DateTime? CompletedAt { get; set; }
}

public class MassActionProgress
{
    [BsonElement("total")]
    public int Total { get; set; }

    /// <summary>Хотя бы одна из частей действия реально применилась к лиду.</summary>
    [BsonElement("succeeded")]
    public int Succeeded { get; set; }

    /// <summary>Менять было нечего (теги уже стоят / статус уже такой / лид уже на ноде) — без событий.</summary>
    [BsonElement("unchanged")]
    public int Unchanged { get; set; }

    /// <summary>У чата нет lead state — синтетику не создаём, цель пропущена.</summary>
    [BsonElement("skipped")]
    public int Skipped { get; set; }

    [BsonElement("failed")]
    public int Failed { get; set; }
}

/// <summary>
/// Что сделать с каждым лидом выборки — любая комбинация частей, минимум одна.
/// Порядок применения: движение по воронке → статус → теги → прочитка; явный статус
/// перекрывает статус, который дала нода (та же семантика, что у PATCH
/// .../chats/{chatId}/state). Отличия от PATCH: лид без стейта пропускается
/// (синтетический Manual-лид не создаётся), а теги меняются точечно
/// (remove/add, см. LeadStateRepository.ChangeTags), а не полной заменой.
/// </summary>
public class MassActionChangesDocument
{
    /// <summary>Движение по воронке — не более одного варианта (см. наследников MassActionMoveDocument).</summary>
    [BsonElement("move")]
    [BsonIgnoreIfNull]
    public MassActionMoveDocument? Move { get; set; }

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    [BsonIgnoreIfNull]
    public LeadFunnelStatus? Status { get; set; }

    [BsonElement("removeTagIds")]
    public List<Guid> RemoveTagIds { get; set; } = [];

    [BsonElement("addTags")]
    public List<TagDocument> AddTags { get; set; } = [];

    /// <summary>Пометить входящие сообщения чата прочитанными (HTTP-вызов tgengine /actions/read).</summary>
    [BsonElement("markRead")]
    public bool MarkRead { get; set; }
}

/// <summary>
/// Движение лида по воронке. Любой вариант — самая тяжёлая часть задания: целевая нода
/// может слать сообщения через общий ActionWorker, поэтому задание с движением идёт
/// в медленном темпе (MassActions:Rates:WithMove).
/// </summary>
[BsonDiscriminator(RootClass = true)]
[BsonKnownTypes(typeof(SetPositionMoveDocument))]
[BsonKnownTypes(typeof(RepeatCurrentNodeMoveDocument))]
[BsonKnownTypes(typeof(NextNodeMoveDocument))]
[BsonKnownTypes(typeof(BindCampaignMoveDocument))]
public abstract class MassActionMoveDocument
{
}

/// <summary>Поставить лида на конкретную ноду. Лид уже на ней — Unchanged, действия не перезапускаются
/// (для перезапуска есть RepeatCurrentNodeMoveDocument).</summary>
public sealed class SetPositionMoveDocument : MassActionMoveDocument
{
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("funnelId")]
    public Guid FunnelId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("flowId")]
    public Guid FlowId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("nodeId")]
    public Guid NodeId { get; set; }
}

/// <summary>
/// Повторить текущий степ: повторный вход в текущую ноду лида — pending-таски отменяются,
/// действия и пуши ноды пересоздаются и реально выполняются ещё раз
/// (через LeadProgressionService.SetLeadFunnelPosition на текущую позицию).
/// </summary>
public sealed class RepeatCurrentNodeMoveDocument : MassActionMoveDocument
{
}

/// <summary>Перейти на следующую ноду по исходящим граням текущей (как естественный переход;
/// нет граней — лид завершает воронку со статусом Finished).</summary>
public sealed class NextNodeMoveDocument : MassActionMoveDocument
{
}

/// <summary>
/// Привязать лида к кампании и запустить по её флоу. Кроме выбора оператора
/// (CampaignId + Flow) несёт снапшот кампании на момент создания задания:
/// имя и точку входа выбранного флоу — исполнителю не нужно ходить в campaigns
/// за ними пер-лид (остаётся только пер-лидовая регистрация BindLead).
/// Лид, уже привязанный к какой-либо кампании, пропускается (Skipped).
/// </summary>
public sealed class BindCampaignMoveDocument : MassActionMoveDocument
{
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("campaignId")]
    public Guid CampaignId { get; set; }

    /// <summary>Какой флоу кампании получает лид (выбор оператора).</summary>
    [BsonElement("flow")]
    [BsonRepresentation(BsonType.String)]
    public CampaignBindTrafficType Flow { get; set; }

    [BsonElement("campaignName")]
    public string CampaignName { get; set; } = default!;

    // Точка входа выбранного флоу (снапшот из campaigns при создании задания)
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("funnelId")]
    public Guid FunnelId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("flowId")]
    public Guid FlowId { get; set; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    [BsonElement("nodeId")]
    public Guid NodeId { get; set; }
}
