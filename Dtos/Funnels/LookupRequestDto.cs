namespace states.Dtos.Funnels
{
    /// <summary>
    /// Запрос имён сущностей по id. Списки опциональны: отсутствующий или пустой —
    /// «этот тип не нужен». SpaceIds этим сервисом не резолвятся (имена спейсов
    /// живут в другом сервисе) — поле входит в общий контракт лукапа BFF.
    /// </summary>
    public sealed record LookupRequestDto(
        Guid TenantId,
        List<Guid>? SpaceIds = null,
        List<Guid>? FunnelIds = null,
        List<Guid>? FlowIds = null,
        List<Guid>? NodeIds = null,
        List<Guid>? TagIds = null);
}
