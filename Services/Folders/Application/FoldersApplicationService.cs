using states.Dtos.Folders;
using states.Mongo.Repositories;
using states.Services.Folders.Mapping;
using states.Services.TgEngineService;
using static states.Exceptions.Funnels.FunnelExceptions;

namespace states.Services.Folders.Application
{
    public class FoldersApplicationService(
        IFoldersRepository foldersRepository,
        ITGEngineClient tgEngineClient,
        ILogger<FoldersApplicationService> logger) : IFoldersApplicationService
    {
        public async Task<FolderDto> CreateFolder(FolderCreateDto dto, CancellationToken ct)
        {
            var document = await foldersRepository.Create(
                dto.TenantId, dto.SpaceId, dto.FunnelId, dto.Name, dto.Order,
                isHidden: false, ct: ct);
            return document.ToDto();
        }

        public async Task<IReadOnlyCollection<FolderDto>> GetFolders(
            Guid tenantId, Guid? spaceId, Guid funnelId, CancellationToken ct)
        {
            var documents = await foldersRepository.GetFolders(tenantId, spaceId, funnelId, ct);
            return documents.Select(d => d.ToDto()).ToList();
        }

        public async Task<FolderDto> UpdateFolder(Guid folderId, UpdateFolderDto dto, CancellationToken ct)
        {
            var document = await foldersRepository.Update(folderId, dto.Name, dto.Order, ct);
            return document.ToDto();
        }

        // Удаление темплейта целиком: сначала пресеты папки в tgengine, потом документ
        // папки. При сбое tgengine папка остаётся видимой, и ретрай доводит дело —
        // удаление пресетов по папке идемпотентно (пустая папка не ошибка).
        public async Task DeleteFolder(Guid folderId, CancellationToken ct)
        {
            var folder = await foldersRepository.GetById(folderId, ct)
                ?? throw new KeyNotFoundException($"Folder with id '{folderId}' was not found.");

            // Скрытая папка — системная (FunnelDocument.PresetsFolderId), в ней живут
            // пресеты нод: каскад по ней снёс бы отправку по всей воронке.
            if (folder.IsHidden)
                throw new FolderValidationException(
                    $"Folder '{folderId}' is the system presets folder of the funnel and cannot be deleted.");

            var result = await tgEngineClient.DeletePresetsByFolder(folder.TenantId, folder.FunnelId, folderId, ct);

            await foldersRepository.Delete(folderId, ct);

            logger.LogInformation(
                "Deleted folder {FolderId} of funnel {FunnelId}: {Presets} preset(s), {Files} storage file(s) removed",
                folderId, folder.FunnelId, result.DeletedPresets, result.DeletedFiles);
        }

        public async Task<IReadOnlyCollection<FolderDto>> Reorder(ReorderFoldersDto dto, CancellationToken ct)
        {
            var documents = await foldersRepository.Reorder(
                dto.TenantId, dto.SpaceId, dto.FunnelId, dto.OrderedIds, ct);
            return documents.Select(d => d.ToDto()).ToList();
        }
    }
}
