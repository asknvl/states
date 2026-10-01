namespace states.Exceptions.Funnels
{
    public static class FunnelExceptions
    {
        /// <summary>Невалидная конфигурация флоу при сохранении — мидлвар маппит в 400.</summary>
        public class FlowValidationException(string message) : DomainException(message)
        {
        }

        /// <summary>Невалидные метаданные воронки (пустое имя, длина имени тега) — мидлвар маппит в 400.</summary>
        public class FunnelValidationException(string message) : DomainException(message)
        {
        }

        /// <summary>Невалидная операция над папкой пресетов (удаление скрытой) — мидлвар маппит в 400.</summary>
        public class FolderValidationException(string message) : DomainException(message)
        {
        }
    }
}
