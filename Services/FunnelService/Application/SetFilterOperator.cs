namespace states.Services.FunnelService.Application
{
    /// <summary>Операторы условий по однозначным полям лида (кампания, источник и т.п.).</summary>
    public enum SetFilterOperator
    {
        /// <summary>Значение поля входит в набор.</summary>
        IsAnyOf,
        /// <summary>
        /// Значение поля НЕ входит в набор. Лид с незаполненным полем подходит
        /// (его значение точно не из набора).
        /// </summary>
        IsNoneOf
    }
}
