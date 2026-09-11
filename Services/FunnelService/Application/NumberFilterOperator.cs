namespace states.Services.FunnelService.Application
{
    /// <summary>
    /// Операторы числового сравнения. Шире, чем в фильтрах чатов tgengine (там только
    /// &gt;, &lt;, =): без &gt;= условие «депозитов от N» невыразимо.
    /// </summary>
    public enum NumberFilterOperator
    {
        Equals,
        GreaterThan,
        GreaterThanOrEquals,
        LessThan,
        LessThanOrEquals
    }
}
