using states.Mongo.Documents.Outbox;

namespace states.Mongo.Repositories;

public interface IOutboxRepository
{
    /// <summary>
    /// Идемпотентная постановка в очередь: документ с занятым Id (повторная обработка того же
    /// события) молча пропускается. false — уже стоит в очереди или уже доставлен.
    /// </summary>
    Task<bool> TryAdd(OutboxDocument document, CancellationToken ct);
    Task<OutboxDocument?> TakeNext(TimeSpan claimTimeout, CancellationToken ct);

    /// <summary>
    /// Лежит ли в очереди более раннее lead-событие того же чата (version меньше). Пока лежит,
    /// текущее публиковать нельзя — иначе события одного лида уйдут в Kafka не по порядку.
    /// </summary>
    Task<bool> HasOlderLeadState(Guid chatId, long version, CancellationToken ct);

    /// <summary>
    /// Возвращает захваченный документ в очередь: снова взять его можно будет через delay.
    /// </summary>
    Task Defer(Guid id, TimeSpan claimTimeout, TimeSpan delay, CancellationToken ct);

    Task Delete(Guid id, CancellationToken ct);

    /// <summary>
    /// createdAt старейшего документа очереди (null — очередь пуста). Сигнал backpressure
    /// для масс-действий: возраст растёт — дренаж не успевает, джобы притормаживают,
    /// чтобы не голодили события живого трафика. Один запрос по индексу createdAt.
    /// </summary>
    Task<DateTime?> GetOldestCreatedAt(CancellationToken ct);
}
