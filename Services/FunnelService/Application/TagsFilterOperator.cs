namespace states.Services.FunnelService.Application
{
    /// <summary>Операторы условий по тегам лида (у лида их много — операторы Has*, а не Is*).</summary>
    public enum TagsFilterOperator
    {
        /// <summary>Есть хотя бы один тег из набора.</summary>
        HasAnyOf,
        /// <summary>Есть все теги из набора (могут быть и другие).</summary>
        HasAllOf,
        /// <summary>Нет ни одного тега из набора; лид без тегов подходит.</summary>
        HasNoneOf,
        /// <summary>Есть хотя бы один тег, и все теги лида входят в набор.</summary>
        HasOnly
    }
}
