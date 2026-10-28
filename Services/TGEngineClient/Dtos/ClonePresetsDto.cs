namespace states.Services.TGEngineClient.Dtos;

public sealed record ClonePresetsRequestDto(
    Guid TenantId,
    Guid TargetSpaceId,
    Guid TargetFunnelId,
    List<ClonePresetItemDto> Items);

public sealed record ClonePresetItemDto(
    Guid SourcePresetId,
    Guid NewPresetId,
    Guid? TargetFolderId);

public sealed record ClonePresetsResultDto(
    int Created,
    int AlreadyExisted);

public sealed record ClonePresetsCrossTenantRequestDto(
    Guid SourceTenantId,
    Guid TargetTenantId,
    Guid TargetSpaceId,
    Guid TargetFunnelId,
    List<ClonePresetItemDto> Items,
    Guid? AuthorId,
    string? AuthorName);

public sealed record ClonePresetsCrossTenantResultDto(
    int Created,
    int AlreadyExisted,
    int CopiedFiles,
    int ReusedFiles);

public sealed record GetFunnelPresetRefsRequestDto(
    Guid TenantId,
    Guid FunnelId);

public sealed record PresetRefDto(
    Guid PresetId,
    Guid FolderId);

public sealed record DeletePresetsByFolderRequestDto(
    Guid TenantId,
    Guid FunnelId,
    Guid FolderId);

public sealed record DeletePresetsByFolderResultDto(
    int DeletedPresets,
    int DeletedFiles);
