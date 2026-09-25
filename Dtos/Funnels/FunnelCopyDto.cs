namespace states.Dtos.Funnels
{
    /// <summary>
    /// TenantId и SpaceId — скоуп доступа: обязаны совпадать с воронкой-источником, иначе 404.
    /// TargetSpaceId — спейс, в котором создаётся копия (в пределах тенанта); null — спейс источника.
    /// Имя копии; null/пусто — имя оригинала с суффиксом «(копия)», при занятости «(копия N)».
    /// Описание копии; null — описание оригинала, иначе значение как есть (пустая строка очищает).
    /// </summary>
    public sealed record FunnelCopyDto(
        Guid TenantId,
        Guid SpaceId,
        Guid? TargetSpaceId,
        string? Name,
        string? Description);
}
