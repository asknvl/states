namespace states.Exceptions.Funnels
{
    public static class FunnelExceptions
    {
        /// <summary>Невалидная конфигурация флоу при сохранении — мидлвар маппит в 400.</summary>
        public class FlowValidationException(string message) : DomainException(message)
        {
        }
    }
}
