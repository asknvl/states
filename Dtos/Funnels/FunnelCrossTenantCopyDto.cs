namespace states.Dtos.Funnels
{
    /// <summary>
    /// Полная независимая копия системной воронки-образца в другой тенант/спейс.
    /// Источник не передаётся: образец ищется среди всех воронок системы по зарезервированному
    /// имени, его тенант/спейс/id берутся из найденного документа; не найден — 404.
    /// TargetTenantId/TargetSpaceId — куда создаётся копия.
    /// Name — имя копии, обязательно (служебное имя образца наружу не уходит); занято в целевом спейсе — 409.
    /// Описание копии; null — описание оригинала, иначе значение как есть (пустая строка очищает).
    /// PresetAuthorId/PresetAuthorName — автор, проставляемый всем клонам пресетов как есть;
    /// null — у клонов автора нет.
    /// </summary>
    public sealed record SampleFunnelCopyDto(
        Guid TargetTenantId,
        Guid TargetSpaceId,
        string? Name,
        string? Description,
        Guid? PresetAuthorId = null,
        string? PresetAuthorName = null);
}
