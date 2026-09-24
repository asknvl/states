namespace states.Exceptions.Funnels
{
    /// <summary>
    /// Имя воронки занято в спейсе (уникальный индекс tenantId+spaceId+name без учёта регистра) —
    /// мидлвар маппит в 409.
    /// </summary>
    public class FunnelNameConflictException(string message) : DomainException(message)
    {
    }
}
