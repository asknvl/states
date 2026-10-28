namespace states.Dtos.Funnels
{
    /// <summary>
    /// Полная независимая копия воронки в другой тенант/спейс.
    /// SourceTenantId/SourceSpaceId — скоуп доступа: обязаны совпадать с воронкой-источником, иначе 404.
    /// TargetTenantId/TargetSpaceId — куда создаётся копия.
    /// Имя копии; null/пусто — имя оригинала с суффиксом «(копия)», при занятости «(копия N)».
    /// Описание копии; null — описание оригинала, иначе значение как есть (пустая строка очищает).
    /// PresetAuthorId/PresetAuthorName — автор, проставляемый всем клонам пресетов как есть;
    /// null — у клонов автора нет.
    /// </summary>
    public sealed record FunnelCrossTenantCopyDto(
        Guid SourceTenantId,
        Guid SourceSpaceId,
        Guid SourceFunnelId,
        Guid TargetTenantId,
        Guid TargetSpaceId,
        string? Name,
        string? Description,
        Guid? PresetAuthorId = null,
        string? PresetAuthorName = null);
}
