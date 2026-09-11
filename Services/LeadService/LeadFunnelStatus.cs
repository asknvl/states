namespace states.Services.LeadService
{
    public enum LeadFunnelStatus
    {
        Nothing,
        Waiting,
        Manual,
        Finished,
        Blocked,

        // Лид выпал из автоматики из-за ошибки (упавший критичный экшен, битая конфигурация
        // воронки). В отличие от Manual — «оператор осознанно забрал лида» — Error сигналит,
        // что лида никто не ведёт и требуется вмешательство. Для воркеров эквивалентен
        // Manual: вся автоматика по лиду глушится.
        Error
    }
}
