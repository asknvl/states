namespace states.Dtos.Folders
{
    /// <summary>
    /// Импорт видимых (операторских) папок пресетов из воронки-источника в целевую.
    /// TenantId и SpaceId — скоуп источника: SourceFunnelId обязан лежать в них, иначе 404;
    /// целевая воронка должна принадлежать тому же тенанту (её спейс может отличаться).
    /// FolderIds: null/пусто — все видимые папки источника. Повторный импорт той же папки
    /// в ту же воронку — 409.
    /// </summary>
    public sealed record ImportPresetFoldersDto(
        Guid TenantId,
        Guid SpaceId,
        Guid SourceFunnelId,
        List<Guid>? FolderIds);

    public sealed record ImportPresetFoldersResultDto(
        IReadOnlyList<FolderDto> Folders,
        int PresetsImported);
}
