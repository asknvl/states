namespace states.Dtos.Funnels
{
    /// <summary>Имя копии; null/пусто — имя оригинала с суффиксом «(копия)».</summary>
    public sealed record FunnelCopyDto(string? Name);
}
