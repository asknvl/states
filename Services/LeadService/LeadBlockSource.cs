namespace states.Services.LeadService
{
    // Кто заблокировал лида (заполнено только при Status == Blocked):
    // Lead — лид сам заблокировал бота (событие деактивации из tgengine); снимается
    //        автоматически первым входящим сообщением (см. UnblockByChatId).
    // Operator — ручная блокировка оператором (статус Blocked через PATCH /lead-states);
    //        входящие её НЕ снимают, разблокирует только оператор, поставив другой статус.
    public enum LeadBlockSource
    {
        Lead,
        Operator
    }
}
