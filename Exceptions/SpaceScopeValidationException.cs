namespace states.Exceptions
{
    /// <summary>Невалидный спейс-скоуп списочного запроса (tenantId, spaceIds) — мидлвар маппит в 400.</summary>
    public class SpaceScopeValidationException(string message) : DomainException(message)
    {
    }
}
