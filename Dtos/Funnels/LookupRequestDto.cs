namespace states.Dtos.Funnels
{
    /// <summary>
    /// Запрос имён сущностей по id. Списки id опциональны: отсутствующий или пустой —
    /// «этот тип не нужен». SpaceIds — скоуп доступа пользователя: непустой список
    /// ограничивает выдачу этими спейсами, пустой/отсутствующий — весь тенант.
    /// Имена самих спейсов живут в другом сервисе и здесь не резолвятся.
    /// </summary>
    public sealed record LookupRequestDto(
        Guid TenantId,
        List<Guid>? SpaceIds = null,
        List<Guid>? FunnelIds = null,
        List<Guid>? FlowIds = null,
        List<Guid>? NodeIds = null,
        List<Guid>? TagIds = null);
}
