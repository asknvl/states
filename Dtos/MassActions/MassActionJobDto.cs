using states.Mongo.Documents.MassActions;

namespace states.Dtos.MassActions;

public sealed record MassActionJobDto(
    Guid Id,
    Guid TenantId,
    Guid SpaceId,
    List<Guid> BotIds,
    string Name,
    Guid? AuthorId,
    string? AuthorName,
    MassActionChangesDto Changes,
    MassActionJobStatus Status,
    MassActionProgressDto Progress,
    string? WaitingReason,
    DateTime CreatedAt,
    DateTime? CompletedAt);

/// <summary>
/// Счётчики из документа задания (O(1), без обхода целей) + расчётные поля.
/// Processed может отставать от суммы статусов целей на единицы (инкремент и отметка
/// цели — разные записи); при завершении счётчики пересчитываются точно.
/// </summary>
public sealed record MassActionProgressDto(
    int Total,
    int Succeeded,
    int Unchanged,
    int Skipped,
    int Failed,
    int Processed,
    double Percent,
    double? ItemsPerSecond,
    DateTime? EstimatedCompletionAt);

/// <summary>
/// SpaceIds — скоуп доступа вызывающего (разрешённые юзеру спейсы): пустой = весь тенант.
/// BotIds — необязательный фильтр по ботам; пустой = все боты.
/// </summary>
public sealed record SearchMassActionJobsRequestDto(
    Guid TenantId,
    List<Guid>? SpaceIds,
    List<Guid>? BotIds,
    List<MassActionJobStatus>? Statuses,
    Guid? CursorId,    
    int Limit = 50);

public sealed record MassActionJobsDto(
    bool HasMore,
    Guid? NextCursorId,
    List<MassActionJobDto> Jobs);

/// <summary>SpaceId — спейс задания: несовпадение неотличимо от несуществующего задания (404).</summary>
public sealed record SearchMassActionTargetsRequestDto(
    Guid TenantId,
    Guid SpaceId,
    Guid JobId,
    List<MassActionTargetStatus>? Statuses,
    Guid? CursorId,
    int Limit = 100);

public sealed record MassActionTargetDto(
    Guid Id,
    Guid ChatId,
    MassActionTargetStatus Status,
    string? Error,
    DateTime? ProcessedAt);

public sealed record MassActionTargetsDto(
    bool HasMore,
    Guid? NextCursorId,
    List<MassActionTargetDto> Targets);
