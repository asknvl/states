namespace states.Dtos.Funnels
{
    /// <summary>
    /// Имя копии; null/пусто — имя оригинала с суффиксом «(копия)».
    /// Описание копии; null — описание оригинала, иначе значение как есть (пустая строка очищает).
    /// </summary>
    public sealed record FunnelCopyDto(string? Name, string? Description);
}
