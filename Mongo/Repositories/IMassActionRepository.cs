using states.Mongo.Documents.MassActions;

namespace states.Mongo.Repositories;

public interface IMassActionRepository
{
    #region jobs
    /// <summary>
    /// Вставляет документ задания. false — сработал unique-индекс по (tenantId, idempotencyKey):
    /// задание с этим ключом уже создано, вызывающий код возвращает его.
    /// </summary>
    Task<bool> TryInsertJob(MassActionJobDocument job, CancellationToken ct);

    Task<MassActionJobDocument?> GetJob(Guid tenantId, Guid jobId, CancellationToken ct);
    Task<MassActionJobDocument?> GetJob(Guid jobId, CancellationToken ct);
    Task<MassActionJobDocument?> GetJobByIdempotencyKey(Guid tenantId, string idempotencyKey, CancellationToken ct);

    /// <summary>Листинг заданий: spaceIds — скоуп доступа вызывающего, botIds — фильтр по ботам, от новых к старым.</summary>
    Task<List<MassActionJobDocument>> SearchJobs(
        Guid tenantId,
        List<Guid>? spaceIds,
        List<Guid>? botIds,
        List<MassActionJobStatus>? statuses,
        Guid? cursorId,
        int limit,
        CancellationToken ct);

    /// <summary>
    /// Есть ли у спейса задание в статусе InProgress: один запущенный джоб на спейс — джобы
    /// разных спейсов тенанта идут параллельно, общее число одновременно исполняемых держит
    /// MassActions:MaxParallelJobs воркера, а живой трафик — backpressure по outbox.
    /// </summary>
    Task<bool> HasActiveJob(Guid tenantId, Guid spaceId, CancellationToken ct);

    /// <summary>Все InProgress-задания (для воркера), от старых к новым.</summary>
    Task<List<MassActionJobDocument>> GetActiveJobs(CancellationToken ct);

    /// <summary>Cancelled-задания с неудалёнными целями — воркер докатывает удаление после краша.</summary>
    Task<List<MassActionJobDocument>> GetCancelledUnpurgedJobs(CancellationToken ct);

    /// <summary>
    /// Условный переход статуса задания: применяется, только если текущий статус в from.
    /// null — задание не найдено или стоит в другом статусе (вызывающий различает сам).
    /// </summary>
    Task<MassActionJobDocument?> TryTransitionJob(
        Guid tenantId,
        Guid jobId,
        MassActionJobStatus[] from,
        MassActionJobStatus to,
        CancellationToken ct);

    /// <summary>
    /// Условное завершение: InProgress → Completed + точные счётчики (пересчитанные агрегацией
    /// по целям — $inc-счётчик мог отстать на единицу при падении инстанса между отметкой цели
    /// и инкрементом) + completedAt. false — задание уже не InProgress (пауза/отмена успели раньше).
    /// </summary>
    Task<bool> TryCompleteJob(Guid jobId, MassActionProgress exactProgress, CancellationToken ct);

    /// <summary>$inc счётчика прогресса по результату цели. Зовётся только при успешной отметке цели (гвард InProgress).</summary>
    Task IncProgress(Guid jobId, MassActionTargetStatus outcome, CancellationToken ct);

    /// <summary>Точный пересчёт счётчиков одной агрегацией по целям (Total — из документа задания, цели могли уйти по TTL).</summary>
    Task<MassActionProgress> RecountProgress(Guid jobId, int total, CancellationToken ct);

    /// <summary>Перезаписывает счётчики задания (после retry-failed).</summary>
    Task SetProgress(Guid jobId, MassActionProgress progress, CancellationToken ct);

    Task SetWaitingReason(Guid jobId, string? reason, CancellationToken ct);
    Task MarkTargetsPurged(Guid jobId, CancellationToken ct);
    #endregion

    #region targets
    /// <summary>
    /// Вставка целей пачкой, идемпотентно: дубликаты по unique (jobId, chatId) молча
    /// пропускаются (ordered:false) — повторная вставка той же пачки после обрыва безопасна.
    /// </summary>
    Task InsertTargets(List<MassActionTargetDocument> targets, CancellationToken ct);

    /// <summary>Атомарный клейм: первая Pending-цель задания (FIFO по _id) → InProgress + claimedAt.</summary>
    Task<MassActionTargetDocument?> ClaimNextTarget(Guid jobId, CancellationToken ct);

    /// <summary>
    /// Отметка результата с гвардом: {_id, status: InProgress} → терминальный статус + processedAt
    /// (+error). false — цель уже переотмечена (reclaim успел вернуть её и другой инстанс обработал):
    /// прогресс инкрементировать нельзя, иначе цель посчитается дважды.
    /// </summary>
    Task<bool> FinishTarget(Guid targetId, MassActionTargetStatus outcome, string? error, CancellationToken ct);

    Task<long> CountTargets(Guid jobId, MassActionTargetStatus status, CancellationToken ct);

    /// <summary>Возвращает в Pending цели, зависшие InProgress дольше claimTimeout (инстанс умер посреди работы).</summary>
    Task<long> ReclaimStuckTargets(TimeSpan claimTimeout, CancellationToken ct);

    /// <summary>Failed → Pending (кнопка «повторить упавшие»). Возвращает число переведённых целей.</summary>
    Task<long> RetryFailedTargets(Guid jobId, CancellationToken ct);

    Task DeleteTargets(Guid jobId, CancellationToken ct);

    Task<List<MassActionTargetDocument>> SearchTargets(
        Guid tenantId,
        Guid jobId,
        List<MassActionTargetStatus>? statuses,
        Guid? cursorId,
        int limit,
        CancellationToken ct);
    #endregion
}
