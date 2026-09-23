namespace states.Exceptions
{
    /// <summary>
    /// tgengine отклонил запрос states как невалидный (400/404) — например, источник
    /// клонирования пресета удалён или лежит в чужой воронке. Мидлвар маппит в 400,
    /// текст tgengine уходит клиенту как detail.
    /// </summary>
    public class TgEngineRejectedException(string message) : DomainException(message)
    {
    }
}
