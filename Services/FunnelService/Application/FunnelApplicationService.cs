using states.Dtos.Folders;
using states.Dtos.Funnels;
using states.Dtos.Nodes;
using states.Exceptions;
using states.Exceptions.Funnels;
using states.Mongo.Documents;
using states.Mongo.Documents.Edges;
using states.Mongo.Documents.Edges.Conditions;
using states.Mongo.Documents.Nodes;
using states.Mongo.Mappers;
using states.Mongo.Repositories;
using states.Mongo.Documents.Folders;
using states.Services.Folders;
using states.Services.Folders.Mapping;
using states.Services.TGEngineClient.Dtos;
using states.Services.TgEngineService;
using static states.Exceptions.Funnels.FunnelExceptions;

namespace states.Services.FunnelService.Application
{
    public class FunnelApplicationService : IFunnelsApplicationService
    {
        private readonly IFunnelsRepository funnelsRepository;
        private readonly IFunnelRuntimeSupervisor runtimeSupervisor;
        private readonly IFoldersRepository foldersRepository;
        private readonly ITenantTagsRepository tenantTagsRepository;
        private readonly ITGEngineClient tgEngineClient;
        private readonly FunnelTagResolver tagResolver;
        private readonly IConfiguration configuration;
        private readonly ILogger<FunnelApplicationService> logger;

        private const string uniqueFunnelName = "sample:funnel:V7mK2pQ9xR4tN8wB";

        public FunnelApplicationService(
            IFunnelsRepository repository,
            IFunnelRuntimeSupervisor runtimeSupervisor,
            IFoldersRepository foldersRepository,
            ITenantTagsRepository tenantTagsRepository,
            ITGEngineClient tgEngineClient,
            FunnelTagResolver tagResolver,
            IConfiguration configuration,
            ILogger<FunnelApplicationService> logger)
        {
            this.funnelsRepository = repository;
            this.runtimeSupervisor = runtimeSupervisor;
            this.foldersRepository = foldersRepository;
            this.tenantTagsRepository = tenantTagsRepository;
            this.tgEngineClient = tgEngineClient;
            this.tagResolver = tagResolver;
            this.configuration = configuration;
            this.logger = logger;
        }

        #region funnels
        public async Task<FunnelDto> Create(FunnelCreateDto dto, CancellationToken ct)
        {
            var funnel = dto.ToDocument();
            funnel.Name = NormalizeNewName(dto.Name);

            funnel.AiRouterModelPresetId = configuration.GetValue<Guid>("AiDefaults:AiRouterModelPresetId");
            funnel.AiReplyModelPresetId = configuration.GetValue<Guid>("AiDefaults:AiReplyModelPresetId");
            funnel.AiReplyTemperature = configuration.GetValue<double>("AiDefaults:AiReplyTemperature");

            var folder = await foldersRepository.Create(
                tenantId: dto.TenantId,
                spaceId: dto.SpaceId,
                funnelId: funnel.Id,
                name: funnel.Name,
                order: 0,
                isHidden: true,
                ct: ct);

            funnel.PresetsFolderId = folder.Id;            

            await funnelsRepository.Create(funnel, ct);
            runtimeSupervisor.NotifyCreated(funnel.ToDto([]));
            return funnel.ToFunnelDto([]);
        }

        public async Task<FunnelDto> Copy(Guid funnelId, FunnelCopyDto dto, CancellationToken ct)
        {
            if (dto.TenantId == Guid.Empty)
                throw new SpaceScopeValidationException("tenantId is required.");
            if (dto.SpaceId == Guid.Empty)
                throw new SpaceScopeValidationException("spaceId is required.");
            if (dto.TargetSpaceId == Guid.Empty)
                throw new SpaceScopeValidationException("targetSpaceId must not be an empty guid.");

            var source = await funnelsRepository.Get(funnelId);

            // Скоуп доступа: воронка ищется по (tenantId, spaceId, funnelId). Несовпадение —
            // те же 404, что и для несуществующей: чужому тенанту нечего знать о её существовании.
            if (source.TenantId != dto.TenantId || source.SpaceId != dto.SpaceId)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");

            // Копия в другой спейс тенанта легальна: пресеты клонируются с целевым spaceId,
            // а защита общих медиа при удалении в tgengine действует на весь тенант.
            var targetSpaceId = dto.TargetSpaceId ?? source.SpaceId;

            // Имена ЦЕЛЕВОГО спейса, без учёта регистра — как у уникального индекса. Занятое
            // явное имя — 409 до побочных эффектов: на insert он пришёл бы после папок и клонов
            // пресетов, а осиротевшие клоны навсегда держат файлы в S3 (занятость файлов
            // tgengine считает по тенанту). Без имени — первый свободный суффикс. Гонка между
            // выборкой и insert не закрыта — редкость, insert остаётся арбитром (тот же 409).
            var takenNames = (await funnelsRepository.GetNames(source.TenantId, targetSpaceId, ct))
                .Select(n => n.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            string name;
            if (string.IsNullOrWhiteSpace(dto.Name))
            {
                name = PickCopyName(source.Name, takenNames);
            }
            else
            {
                name = NormalizeNewName(dto.Name);
                if (takenNames.Contains(name))
                    throw new FunnelNameConflictException(
                        $"Funnel with name '{name}' already exists in space '{targetSpaceId}'.");
            }

            var description = dto.Description ?? source.Description;

            var copyId = Guid.CreateVersion7();

            // Порядок побочных эффектов: папки → клоны пресетов → insert воронки последним.
            // Всё созданное до упавшего insert ссылается на ещё не существующий funnelId,
            // нигде не всплывает и не мешает; повтор запроса создаст копию заново.

            var folderMap = new Dictionary<Guid, Guid>();
            foreach (var folder in await foldersRepository.GetAllByFunnel(source.TenantId, funnelId, ct))
            {
                var folderCopy = await foldersRepository.Create(
                    source.TenantId, targetSpaceId, copyId, folder.Name, folder.Order, folder.IsHidden,
                    sourceFolderId: folder.Id, ct: ct);
                folderMap[folder.Id] = folderCopy.Id;
            }

            // У воронок, созданных до появления папок, скрытой папки может не быть
            // (Guid.Empty или удалена) — копии заводим свежую, как это делает Create.
            if (!folderMap.TryGetValue(source.PresetsFolderId, out var presetsFolderId))
            {
                var hidden = await foldersRepository.Create(
                    source.TenantId, targetSpaceId, copyId, name, order: 0, isHidden: true, ct: ct);
                presetsFolderId = hidden.Id;
            }

            // Клонируется вся библиотека пресетов воронки, не только используемые нодами.
            // Медиа не перезаливаются: клоны ссылаются на те же файлы хранилища.
            var refs = await tgEngineClient.GetFunnelPresetRefs(source.TenantId, funnelId, ct);
            var presetMap = BuildOrderedPresetMap(refs.Select(r => r.PresetId));

            if (refs.Count > 0)
            {
                var items = refs
                    .Select(r => new ClonePresetItemDto(
                        SourcePresetId: r.PresetId,
                        NewPresetId: presetMap[r.PresetId],
                        // Пресет из неизвестной папки (её удалили) остаётся с тем же битым
                        // folderId, что и оригинал: копия ведёт себя ровно как источник.
                        TargetFolderId: folderMap.TryGetValue(r.FolderId, out var mapped) ? mapped : r.FolderId))
                    .ToList();

                await tgEngineClient.ClonePresets(source.TenantId, targetSpaceId, copyId, items, ct);
            }

            var copy = BuildCopy(source, copyId, source.TenantId, targetSpaceId, name, description, presetsFolderId,
                presetMap, tagMap: null, out var unmappedPresetIds, out _);

            if (unmappedPresetIds.Count > 0)
                logger.LogWarning(
                    "Funnel {FunnelId} copy: {Count} preset reference(s) not found in the funnel library, left as-is: {PresetIds}",
                    funnelId, unmappedPresetIds.Count, string.Join(", ", unmappedPresetIds));

            // Кампании спейсовые, их id в другой спейс не копируются: campaign-условия
            // вырезаются из condition-граней целиком (сами грани остаются condition-гранями).
            if (targetSpaceId != source.SpaceId)
            {
                var strippedConditions = StripCampaignConditions(copy.Flows);
                if (strippedConditions > 0)
                    logger.LogInformation(
                        "Funnel {FunnelId} copied to another space {TargetSpaceId}: {Count} campaign condition(s) removed (campaign ids are space-scoped)",
                        funnelId, targetSpaceId, strippedConditions);
            }

            foreach (var tag in source.Tags)
                await tenantTagsRepository.RegisterUsage(source.TenantId, tag.Id, targetSpaceId, copyId);

            await funnelsRepository.Create(copy, ct);

            var tags = await tagResolver.Resolve(copy);
            runtimeSupervisor.NotifyCreated(copy.ToDto(tags));
            return copy.ToFunnelDto(tags);
        }

        public async Task CopyToTenant(SampleFunnelCopyDto dto, CancellationToken ct)
        {
            if (dto.TargetTenantId == Guid.Empty)
                throw new SpaceScopeValidationException("targetTenantId is required.");
            if (dto.TargetSpaceId == Guid.Empty)
                throw new SpaceScopeValidationException("targetSpaceId is required.");

            // Имя копии обязательно: дефолт «имя источника (копия)» раскрыл бы целевому
            // тенанту служебное имя образца. NormalizeNewName заодно не пропустит само
            // зарезервированное имя — второй образец в системе не появится.
            if (string.IsNullOrWhiteSpace(dto.Name))
                throw new FunnelValidationException("name is required.");
            var name = NormalizeNewName(dto.Name);

            // Источник — системная воронка-образец, ищется по зарезервированному имени среди
            // всех воронок системы; её тенант, спейс и id берутся из найденного документа.
            var source = await funnelsRepository.FindByName(uniqueFunnelName, ct)
                ?? throw new KeyNotFoundException("Sample funnel was not found.");

            // Имена ЦЕЛЕВОГО спейса целевого тенанта. Конфликт имени — 409 до побочных
            // эффектов: после физического копирования медиа откатывать пришлось бы файлы S3.
            var takenNames = (await funnelsRepository.GetNames(dto.TargetTenantId, dto.TargetSpaceId, ct))
                .Select(n => n.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (takenNames.Contains(name))
                throw new FunnelNameConflictException(
                    $"Funnel with name '{name}' already exists in space '{dto.TargetSpaceId}'.");

            var description = dto.Description ?? source.Description;

            var copyId = Guid.CreateVersion7();

            // Порядок побочных эффектов тот же, что в Copy: папки → теги → клоны пресетов →
            // insert воронки последним. Созданное до упавшего insert ссылается на ещё не
            // существующий funnelId и нигде не всплывает; повтор запроса создаст копию заново.

            // Папки — в целевом тенанте и без sourceFolderId: ссылка на папку чужого тенанта
            // была бы связью с источником.
            var folderMap = new Dictionary<Guid, Guid>();
            foreach (var folder in await foldersRepository.GetAllByFunnel(source.TenantId, source.Id, ct))
            {
                var folderCopy = await foldersRepository.Create(
                    dto.TargetTenantId, dto.TargetSpaceId, copyId, folder.Name, folder.Order, folder.IsHidden,
                    sourceFolderId: null, ct: ct);
                folderMap[folder.Id] = folderCopy.Id;
            }

            // У воронок, созданных до появления папок, скрытой папки может не быть — заводим свежую.
            if (!folderMap.TryGetValue(source.PresetsFolderId, out var presetsFolderId))
            {
                var hidden = await foldersRepository.Create(
                    dto.TargetTenantId, dto.TargetSpaceId, copyId, name, order: 0, isHidden: true, ct: ct);
                presetsFolderId = hidden.Id;
            }

            // Теги тенантные: пересоздаются по имени в целевом тенанте (одноимённый тег целевого
            // тенанта переиспользуется) с регистрацией usage копии.
            var tagMap = await CloneTagsToTenant(source, dto.TargetTenantId, dto.TargetSpaceId, copyId);

            // Вся библиотека пресетов воронки; медиа копируются физически — у копии свои файлы S3.
            var refs = await tgEngineClient.GetFunnelPresetRefs(source.TenantId, source.Id, ct);
            var presetMap = BuildOrderedPresetMap(refs.Select(r => r.PresetId));

            if (refs.Count > 0)
            {
                var items = refs
                    .Select(r => new ClonePresetItemDto(
                        SourcePresetId: r.PresetId,
                        NewPresetId: presetMap[r.PresetId],
                        // Папка источника удалена — в отличие от Copy, оставить её id нельзя
                        // (это папка другого тенанта): пресет ложится в скрытую папку копии.
                        TargetFolderId: folderMap.TryGetValue(r.FolderId, out var mapped) ? mapped : presetsFolderId))
                    .ToList();

                var cloneResult = await tgEngineClient.ClonePresetsCrossTenant(
                    source.TenantId, dto.TargetTenantId, dto.TargetSpaceId, copyId, items,
                    dto.PresetAuthorId, dto.PresetAuthorName, ct);

                logger.LogInformation(
                    "Funnel {FunnelId} cross-tenant copy {CopyId}: {Created} preset(s) cloned, {Copied} file(s) copied, {Reused} file(s) reused in target tenant {TargetTenantId}",
                    source.Id, copyId, cloneResult.Created, cloneResult.CopiedFiles, cloneResult.ReusedFiles, dto.TargetTenantId);
            }

            var copy = BuildCopy(
                source, copyId, dto.TargetTenantId, dto.TargetSpaceId, name, description, presetsFolderId,
                presetMap, tagMap, out var unmappedPresetIds, out var unmappedTagIds);

            if (unmappedPresetIds.Count > 0)
                logger.LogWarning(
                    "Funnel {FunnelId} cross-tenant copy: {Count} preset reference(s) not found in the funnel library, left as-is: {PresetIds}",
                    source.Id, unmappedPresetIds.Count, string.Join(", ", unmappedPresetIds));

            if (unmappedTagIds.Count > 0)
                logger.LogWarning(
                    "Funnel {FunnelId} cross-tenant copy: {Count} tag reference(s) not found in tenant tags, left as-is: {TagIds}",
                    source.Id, unmappedTagIds.Count, string.Join(", ", unmappedTagIds));

            // Кампании спейсовые: в другом спейсе их id ни с чем не совпадут.
            if (dto.TargetSpaceId != source.SpaceId)
            {
                var strippedConditions = StripCampaignConditions(copy.Flows);
                if (strippedConditions > 0)
                    logger.LogInformation(
                        "Funnel {FunnelId} copied to tenant {TargetTenantId} space {TargetSpaceId}: {Count} campaign condition(s) removed (campaign ids are space-scoped)",
                        source.Id, dto.TargetTenantId, dto.TargetSpaceId, strippedConditions);
            }

            await funnelsRepository.Create(copy, ct);

            // Рантайм уведомляется как при любом создании; наружу копия не отдаётся —
            // клиенту достаточно 200 OK.
            var tags = await tagResolver.Resolve(copy);
            runtimeSupervisor.NotifyCreated(copy.ToDto(tags));
        }

        public async Task<ImportPresetFoldersResultDto> ImportPresetFolders(Guid funnelId, ImportPresetFoldersDto dto, CancellationToken ct)
        {
            if (dto.TenantId == Guid.Empty)
                throw new SpaceScopeValidationException("tenantId is required.");
            if (dto.SpaceId == Guid.Empty)
                throw new SpaceScopeValidationException("spaceId is required.");
            if (dto.SourceFunnelId == Guid.Empty)
                throw new SpaceScopeValidationException("sourceFunnelId is required.");

            var target = await funnelsRepository.Get(funnelId);
            if (target.TenantId != dto.TenantId)
                throw new KeyNotFoundException($"Funnel with id '{funnelId}' was not found.");

            // Скоуп источника — как у копии воронки: несовпадение тенанта/спейса
            // неотличимо от несуществующей воронки.
            var sourceFunnel = await funnelsRepository.Get(dto.SourceFunnelId);
            if (sourceFunnel.TenantId != dto.TenantId || sourceFunnel.SpaceId != dto.SpaceId)
                throw new KeyNotFoundException($"Funnel with id '{dto.SourceFunnelId}' was not found.");

            // Импортируются только видимые папки — операторские шаблоны. Скрытая папка
            // воронки — системная, её содержимое переносит только копирование воронки целиком.
            var visibleFolders = (await foldersRepository.GetAllByFunnel(sourceFunnel.TenantId, sourceFunnel.Id, ct))
                .Where(f => !f.IsHidden)
                .ToList();

            List<FolderDocument> selected;
            if (dto.FolderIds is { Count: > 0 })
            {
                var requested = dto.FolderIds.Distinct().ToList();
                var byId = visibleFolders.ToDictionary(f => f.Id);

                var missing = requested.Where(id => !byId.ContainsKey(id)).ToList();
                if (missing.Count > 0)
                    throw new KeyNotFoundException(
                        $"Folder(s) not found among visible folders of funnel '{sourceFunnel.Id}': {string.Join(", ", missing)}.");

                selected = requested.Select(id => byId[id]).ToList();
            }
            else
            {
                selected = visibleFolders;
            }

            if (selected.Count == 0)
                throw new FunnelValidationException(
                    $"Funnel '{sourceFunnel.Id}' has no visible preset folders to import.");

            // Дружелюбный 409 со списком имён до каких-либо созданий; гонку конкурентных
            // импортов той же папки закрывает unique-индекс sourceFolderId на insert.
            var alreadyImported = await foldersRepository.GetImportedSourceIds(
                target.TenantId, target.Id, selected.Select(f => f.Id).ToList(), ct);

            if (alreadyImported.Count > 0)
            {
                var names = selected
                    .Where(f => alreadyImported.Contains(f.Id))
                    .Select(f => $"'{f.Name}'");
                throw new FolderImportConflictException(
                    $"Folder(s) already imported into funnel '{target.Id}': {string.Join(", ", names)}.");
            }

            var targetFolders = await foldersRepository.GetAllByFunnel(target.TenantId, target.Id, ct);

            // Импортированные папки — в конец списка целевой воронки, с сохранением
            // относительного порядка источника (шаг 1000 — как в Reorder).
            var nextOrder = targetFolders
                .Select(f => f.Order)
                .DefaultIfEmpty(0)
                .Max();

            // Совпадение имени с папкой целевой воронки (или другой импортируемой) — не ошибка:
            // копия получает номер «Имя (2)». Связь с источником держит sourceFolderId, не имя.
            var folderNames = new FolderNameAllocator(targetFolders.Select(f => f.Name));

            var createdFolders = new List<FolderDocument>();

            try
            {
                var folderMap = new Dictionary<Guid, Guid>();
                foreach (var folder in selected)
                {
                    nextOrder += 1000;
                    var folderCopy = await foldersRepository.Create(
                        target.TenantId, target.SpaceId, target.Id, folderNames.Allocate(folder.Name), nextOrder,
                        isHidden: false, sourceFolderId: folder.Id, ct: ct);
                    createdFolders.Add(folderCopy);
                    folderMap[folder.Id] = folderCopy.Id;
                }

                // Пресеты выбранных папок; медиа не перезаливаются. Спейс целевой воронки
                // может отличаться от спейса источника — клон в tgengine это поддерживает.
                var refs = await tgEngineClient.GetFunnelPresetRefs(sourceFunnel.TenantId, sourceFunnel.Id, ct);
                var selectedRefs = refs.Where(r => folderMap.ContainsKey(r.FolderId)).ToList();
                var presetMap = BuildOrderedPresetMap(selectedRefs.Select(r => r.PresetId));
                var items = selectedRefs
                    .Select(r => new ClonePresetItemDto(
                        SourcePresetId: r.PresetId,
                        NewPresetId: presetMap[r.PresetId],
                        TargetFolderId: folderMap[r.FolderId]))
                    .ToList();

                if (items.Count > 0)
                    await tgEngineClient.ClonePresets(target.TenantId, target.SpaceId, target.Id, items, ct);

                logger.LogInformation(
                    "Imported {Folders} preset folder(s), {Presets} preset(s) from funnel {SourceFunnelId} into funnel {TargetFunnelId}",
                    createdFolders.Count, items.Count, sourceFunnel.Id, target.Id);

                return new ImportPresetFoldersResultDto(
                    createdFolders.Select(f => f.ToDto()).ToList(),
                    items.Count);
            }
            catch
            {
                // Компенсация: целевая воронка живая — пустые папки сорвавшегося импорта
                // были бы видимы, а ретрай упирался бы в unique-индекс. Удаляем созданное;
                // токен запроса не используем — компенсация должна отработать и при обрыве.
                foreach (var created in createdFolders)
                {
                    try
                    {
                        await foldersRepository.Delete(created.Id, CancellationToken.None);
                    }
                    catch (Exception cleanupEx)
                    {
                        logger.LogError(cleanupEx,
                            "Failed to delete folder {FolderId} while rolling back preset folder import into funnel {FunnelId}",
                            created.Id, target.Id);
                    }
                }

                throw;
            }
        }

        private static FunnelDocument BuildCopy(
            FunnelDocument source,
            Guid copyId,
            Guid targetTenantId,
            Guid targetSpaceId,
            string name,
            string? description,
            Guid presetsFolderId,
            IReadOnlyDictionary<Guid, Guid> presetMap,
            IReadOnlyDictionary<Guid, Guid>? tagMap,
            out IReadOnlyList<Guid> unmappedPresetIds,
            out IReadOnlyList<Guid> unmappedTagIds)
        {
            // tagMap: null — копия внутри тенанта, id тегов (тенантные) переносятся как есть;
            // иначе — карта id тегов источника → id тегов целевого тенанта.
            // Глубокая копия флоу круговым маппингом документ→дто→документ: маппер покрывает
            // все типы нод/граней/экшенов, и копия не делит мутируемые объекты с оригиналом.
            var flows = source.Flows.Select(f => f.ToDto().ToDocument()).ToList();

            // Id флоу, нод, граней и экшенов у копии свежие: лукап и внешние потребители
            // резолвят их без воронки, и совпадение с оригиналом склеило бы сущности.
            // Ссылки между ними (грани, ChangeFlow) переписываются по картам ниже.
            // Id тегов не трогаем — теги тенантные.
            var flowMap = new Dictionary<Guid, Guid>();
            var nodeMap = new Dictionary<Guid, Guid>();
            foreach (var flow in flows)
            {
                flowMap.TryAdd(flow.Id, Guid.CreateVersion7());
                foreach (var node in flow.Nodes)
                    nodeMap.TryAdd(node.Id, Guid.CreateVersion7());
            }

            // Ссылка за пределы воронки (удалённые флоу/нода) остаётся как есть,
            // копия ведёт себя ровно как оригинал.
            static Guid Map(IReadOnlyDictionary<Guid, Guid> map, Guid id) =>
                map.TryGetValue(id, out var newId) ? newId : id;

            var unmapped = new List<Guid>();

            Guid RemapPreset(Guid presetId)
            {
                if (presetMap.TryGetValue(presetId, out var newId))
                    return newId;

                // Ссылка на пресет вне библиотеки воронки (удалён) — копия наследует
                // её как есть, ровно как оригинал.
                unmapped.Add(presetId);
                return presetId;
            }

            var unmappedTags = new HashSet<Guid>();

            Guid RemapTag(Guid tagId)
            {
                if (tagMap is null || tagId == Guid.Empty)
                    return tagId;

                if (tagMap.TryGetValue(tagId, out var newId))
                    return newId;

                // Тег без документа в tenant_tags (имени нет) — перенести нечего,
                // ссылка остаётся как есть и в целевом тенанте ни с чем не совпадёт.
                unmappedTags.Add(tagId);
                return tagId;
            }

            NodeDataDocument RemapData(NodeDataDocument data)
            {
                switch (data)
                {
                    case SendPresetNodeDataDocument sendPreset:
                        foreach (var action in sendPreset.Actions)
                        {
                            action.Id = Guid.CreateVersion7();
                            action.PresetId = RemapPreset(action.PresetId);
                        }
                        foreach (var push in sendPreset.Pushes)
                        {
                            push.Id = Guid.CreateVersion7();
                            push.PresetId = RemapPreset(push.PresetId);
                        }
                        return sendPreset;

                    case AiReplyNodeDataDocument aiReply:
                        foreach (var push in aiReply.Pushes)
                        {
                            push.Id = Guid.CreateVersion7();
                            push.PresetId = RemapPreset(push.PresetId);
                        }
                        return aiReply;

                    case ManageTagNodeDataDocument manageTag:
                        foreach (var action in manageTag.Actions)
                        {
                            action.Id = Guid.CreateVersion7();
                            action.TagId = RemapTag(action.TagId);
                            if (action.ReplacementTagId is { } replacementTagId)
                                action.ReplacementTagId = RemapTag(replacementTagId);
                        }
                        return manageTag;

                    case ChangeFlowNodeDataDocument changeFlow:
                        return changeFlow with
                        {
                            FlowId = Map(flowMap, changeFlow.FlowId),
                            NodeId = Map(nodeMap, changeFlow.NodeId)
                        };

                    default:
                        return data;
                }
            }

            foreach (var flow in flows)
            {
                flow.Id = flowMap[flow.Id];
                flow.Nodes = flow.Nodes
                    .Select(n => n with { Id = nodeMap[n.Id], Data = RemapData(n.Data) })
                    .ToList();
                flow.Edges = flow.Edges
                    .Select(e => e with
                    {
                        Id = Guid.CreateVersion7(),
                        Source = Map(nodeMap, e.Source),
                        Target = Map(nodeMap, e.Target)
                    })
                    .Select(e => tagMap is not null && e is ConditionEdgeDocument { Condition: { } condition } conditionEdge
                        ? conditionEdge with { Condition = RemapConditionTags(condition, RemapTag) }
                        : e)
                    .ToList();
            }

            unmappedPresetIds = unmapped;
            unmappedTagIds = unmappedTags.ToList();

            return new FunnelDocument
            {
                Id = copyId,
                TenantId = targetTenantId,
                SpaceId = targetSpaceId,
                Name = name,
                Description = description,
                // В другой тенант — только перенесённые теги и без имени: истина по именам — tenant_tags.
                Tags = tagMap is null
                    ? source.Tags.Select(t => new TagDocument { Id = t.Id, Name = t.Name }).ToList()
                    : source.Tags
                        .Where(t => tagMap.ContainsKey(t.Id))
                        .Select(t => tagMap[t.Id])
                        .Distinct()
                        .Select(id => new TagDocument { Id = id })
                        .ToList(),
                Flows = flows,
                PresetsFolderId = presetsFolderId,
                IsActive = source.IsActive,
                IsInputTranslatorOn = source.IsInputTranslatorOn,
                IsOutputTranslatorOn = source.IsOutputTranslatorOn,
                PhotoRecognition = source.PhotoRecognition,
                VideoRecognition = source.VideoRecognition,
                VoiceRecognition = source.VoiceRecognition,
                ReadDelay = source.ReadDelay,
                ReplyDelay = source.ReplyDelay,
                AiRouterModelPresetId = source.AiRouterModelPresetId,
                AiReplyModelPresetId = source.AiReplyModelPresetId,
                AiReplyTemperature = source.AiReplyTemperature,
                GlobalLegend = source.GlobalLegend,
                Restrictions = source.Restrictions,
                ResponseStyle = source.ResponseStyle,
                Variables = source.Variables
                    .Select(v => new VariableDocument { Id = v.Id, Macros = v.Macros, Value = v.Value })
                    .ToList()
            };
        }

        public async Task<FunnelDto> Update(Guid funnelId, FunnelUpdateDto dto, CancellationToken ct)
        {
            var name = NormalizeName(dto.Name);

            // Зарезервированное имя оставляем только самому образцу (правка его описания
            // приходит с тем же именем); переименовать в него другую воронку нельзя.
            if (IsReservedName(name))
            {
                var current = await funnelsRepository.Get(funnelId);
                if (!IsReservedName(current.Name.Trim()))
                    throw new FunnelValidationException($"Funnel name '{name}' is reserved.");
            }

            await funnelsRepository.UpdateMetadata(funnelId, name, dto.Description, ct);
            await RefreshCache(funnelId);
            var document = await funnelsRepository.Get(funnelId);
            return document.ToFunnelDto(await tagResolver.Resolve(document));
        }

        public async Task<Funnel> Get(Guid funnelId, CancellationToken ct)
        {
            var document = await funnelsRepository.Get(funnelId);
            return document.ToDto(await tagResolver.Resolve(document));
        }

        public async Task<IReadOnlyCollection<FunnelDto>> Get(Guid tenantId, IReadOnlyCollection<Guid> spaceIds, Guid? botId, CancellationToken ct)
        {
            ValidateSpaceScope(tenantId, spaceIds);

            var documents = await funnelsRepository.GetFunnels(tenantId, spaceIds, botId, ct);

            var result = new List<FunnelDto>(documents.Count);
            foreach (var document in documents)
                result.Add(document.ToFunnelDto(await tagResolver.Resolve(document)));

            return result;
        }

        public async Task<IReadOnlyCollection<FunnelShortDto>> GetShort(Guid tenantId, IReadOnlyCollection<Guid> spaceIds, CancellationToken ct)
        {
            ValidateSpaceScope(tenantId, spaceIds);

            var documents = await funnelsRepository.GetFunnels(tenantId, spaceIds, null, ct);
            return documents.Select(x => new FunnelShortDto(x.Id, x.Name)).ToList();
        }

        // Скоуп-контракт списочных запросов (воронки, теги): tenantId обязателен, в скоупе —
        // только реальные id спейсов; пустой скоуп (весь тенант) валиден. Наружу — 400 через мидлвар.
        private static void ValidateSpaceScope(Guid tenantId, IReadOnlyCollection<Guid> spaceIds)
        {
            if (tenantId == Guid.Empty)
                throw new SpaceScopeValidationException("tenantId is required.");

            if (spaceIds.Contains(Guid.Empty))
                throw new SpaceScopeValidationException("spaceIds must not contain an empty guid.");
        }

        public async Task SetIsActive(Guid funnelId, bool isActive, CancellationToken ct)
        {
            await funnelsRepository.SetIsActiveState(funnelId, isActive, ct);

            if (isActive)
                runtimeSupervisor.NotifyActivated(funnelId);
            else
                runtimeSupervisor.NotifyDeactivated(funnelId);
        }

        public async Task SetIsTranslatorOn(Guid funnelId, bool? isInputTranslatorOn, bool? isOutputTranslatorOn, CancellationToken ct)
        {
            await funnelsRepository.SetIsTranslatorOn(funnelId, isInputTranslatorOn, isOutputTranslatorOn, ct);
            await RefreshCache(funnelId);
        }

        public async Task SetRecognition(
            Guid funnelId,
            RecognitionType? photoRecognition,
            RecognitionType? videoRecognition,
            RecognitionType? voiceRecognition,
            CancellationToken ct)
        {
            await funnelsRepository.SetRecognition(funnelId, photoRecognition, videoRecognition, voiceRecognition, ct);
            await RefreshCache(funnelId);
        }

        public async Task SetDelays(Guid funnelId, int? readDelay, int? replyDelay, CancellationToken ct)
        {
            await funnelsRepository.SetDelays(funnelId, readDelay, replyDelay, ct);
            await RefreshCache(funnelId);
        }

        public async Task SetAiModels(
            Guid funnelId,
            Guid? aiRouterModelPresetId,
            Guid? aiReplyModelPresetId,
            double? aiReplyTemperature,
            CancellationToken ct)
        {
            await funnelsRepository.SetAiModels(funnelId, aiRouterModelPresetId, aiReplyModelPresetId, aiReplyTemperature, ct);
            await RefreshCache(funnelId);
        }

        public async Task SetAiPrompts(Guid funnelId, string? globalLegend, string? restrictions, string? responseStyle, CancellationToken ct)
        {
            await funnelsRepository.SetAiPrompts(funnelId, globalLegend, restrictions, responseStyle, ct);
            await RefreshCache(funnelId);
        }
        #endregion

        #region tags
        public async Task<IReadOnlyCollection<Tag>> GetTagsByFunnel(Guid funnelId, CancellationToken ct)
        {
            var document = await funnelsRepository.Get(funnelId);
            return await tagResolver.Resolve(document);
        }

        public async Task<IReadOnlyCollection<Tag>> GetTagsByTenant(Guid tenantId, IReadOnlyCollection<Guid> spaceIds, CancellationToken ct)
        {
            ValidateSpaceScope(tenantId, spaceIds);

            // Используемость выводится из воронок (истина членства), а не из usages:
            // usages текут при удалении воронок.
            var usedTagIds = await funnelsRepository.GetUsedTagIds(tenantId, spaceIds, ct);

            var tenantTags = await tenantTagsRepository.GetByIds(tenantId, usedTagIds);
            return tenantTags
                .Select(t => new Tag(t.TagId, t.TagName))
                .OrderBy(t => t.Name, StringComparer.InvariantCultureIgnoreCase)
                .ToList();
        }

        public async Task<IReadOnlyList<Tag>> AddTag(Guid funnelId, string name, CancellationToken ct)
        {
            var funnel = await funnelsRepository.Get(funnelId);

            var (tagId, _) = await tenantTagsRepository.CreateIfNeed(
                funnel.TenantId,
                funnel.SpaceId,
                funnelId,
                NormalizeTagName(name));

            var tags = await funnelsRepository.AddTag(funnelId, tagId, ct);
            await RefreshCache(funnelId);

            return await tagResolver.Resolve(funnel.TenantId, tags);
        }

        public async Task<IReadOnlyList<Tag>> RemoveTag(Guid funnelId, Guid tagId, CancellationToken ct)
        {
            var funnel = await funnelsRepository.Get(funnelId);
            var tags = await funnelsRepository.RemoveTag(funnelId, tagId, ct);
            await tenantTagsRepository.DecreaseTenantTagUsage(tagId, funnelId);
            await RefreshCache(funnelId);
            return await tagResolver.Resolve(funnel.TenantId, tags);
        }

        public async Task<IReadOnlyList<Tag>> UpdateTag(Guid funnelId, Guid tagId, string name, CancellationToken ct)
        {
            var normalizedName = NormalizeTagName(name);
            var funnel = await funnelsRepository.Get(funnelId);
            if (funnel.Tags.All(t => t.Id != tagId))
                throw new KeyNotFoundException($"Tag with id '{tagId}' was not found in funnel '{funnelId}'.");

            await tenantTagsRepository.UpdateTenantTagName(funnel.TenantId, tagId, normalizedName);

            // Тег общий, а в кэше имена материализованы — пересобираем кэш каждой воронки,
            // где тег используется, иначе воркер продолжит писать лидам старое имя.
            var affectedFunnelIds = await funnelsRepository.GetFunnelIdsByTag(funnel.TenantId, tagId, ct);
            foreach (var affectedFunnelId in affectedFunnelIds)
            {
                try
                {
                    await RefreshCache(affectedFunnelId);
                }
                catch (KeyNotFoundException)
                {
                    // воронку могли удалить между выборкой и рефрешем
                }
            }

            return await tagResolver.Resolve(funnel);
        }
        #endregion

        #region variables
        public async Task<IReadOnlyCollection<FunnelVariable>> GetVariables(Guid funnelId, CancellationToken ct)
        {
            var variables = await funnelsRepository.GetVariables(funnelId, ct);
            return variables.Select(v => new FunnelVariable(v.Id, v.Macros, v.Value)).ToList();
        }

        public async Task<IReadOnlyList<FunnelVariable>> AddVariable(Guid funnelId, string macros, string value, CancellationToken ct)
        {
            var variable = new VariableDocument { Macros = macros, Value = value };
            var variables = await funnelsRepository.AddVariable(funnelId, variable, ct);
            await RefreshCache(funnelId);
            return variables.Select(v => new FunnelVariable(v.Id, v.Macros, v.Value)).ToList();
        }

        public async Task<IReadOnlyList<FunnelVariable>> RemoveVariable(Guid funnelId, Guid variableId, CancellationToken ct)
        {
            var variables = await funnelsRepository.RemoveVariable(funnelId, variableId, ct);
            await RefreshCache(funnelId);
            return variables.Select(v => new FunnelVariable(v.Id, v.Macros, v.Value)).ToList();
        }

        public async Task<IReadOnlyList<FunnelVariable>> UpdateVariable(Guid funnelId, Guid variableId, string macros, string value, CancellationToken ct)
        {
            var variables = await funnelsRepository.UpdateVariable(funnelId, variableId, macros, value, ct);
            await RefreshCache(funnelId);
            return variables.Select(v => new FunnelVariable(v.Id, v.Macros, v.Value)).ToList();
        }
        #endregion

        #region flows
        public async Task<Flow> GetFlow(Guid funnelId, Guid flowId, CancellationToken ct)
        {
            var document = await funnelsRepository.Get(funnelId);
            var flow = document.Flows.FirstOrDefault(f => f.Id == flowId)
                ?? throw new KeyNotFoundException($"Flow '{flowId}' not found in funnel '{funnelId}'.");
            return flow.ToDto();
        }

        public async Task<IReadOnlyCollection<FlowShortDto>> GetFlowsShort(Guid funnelId, CancellationToken ct)
        {
            var document = await funnelsRepository.Get(funnelId);
            return document.Flows.Select(f => new FlowShortDto(f.Id, f.Name)).ToList();
        }
        public async Task<Flow> AddFlow(Guid funnelId, Flow flow, CancellationToken ct)
        {
            RemoveOpenEdges(funnelId, flow);
            ConditionValidator.Validate(flow);
            await MaterializeCopiedPresets(funnelId, flow, ct);

            var document = flow.ToDocument();
            await funnelsRepository.AddFlow(funnelId, document, ct);
            await RefreshCache(funnelId);
            return document.ToDto();
        }

        public async Task<Flow> UpdateFlow(Guid funnelId, Flow flow, CancellationToken ct)
        {
            RemoveOpenEdges(funnelId, flow);
            ConditionValidator.Validate(flow);
            await MaterializeCopiedPresets(funnelId, flow, ct);

            var document = flow.ToDocument();
            await funnelsRepository.UpdateFlow(funnelId, document, ct);
            await RefreshCache(funnelId);
            return document.ToDto();
        }

        public async Task RemoveFlow(Guid funnelId, Guid flowId, CancellationToken ct)
        {
            await funnelsRepository.RemoveFlow(funnelId, flowId, ct);
            await RefreshCache(funnelId);
        }
        public async Task<IReadOnlyCollection<NodeShortDto>> GetNodesShort(Guid funnelId, Guid flowId, CancellationToken ct)
        {
            var document = await funnelsRepository.Get(funnelId);
            var flow = document.Flows.FirstOrDefault(f => f.Id == flowId)
                ?? throw new KeyNotFoundException($"Flow '{flowId}' not found in funnel '{funnelId}'.");
            return flow.Nodes.Select(n => new NodeShortDto(n.Id, n.Data.Label)).ToList();
        }
        #endregion

        #region lookup
        public async Task<LookupResponseDto> GetLookupData(LookupRequestDto request, CancellationToken ct)
        {
            var funnelIds = request.FunnelIds?.ToHashSet() ?? [];
            var flowIds = request.FlowIds?.ToHashSet() ?? [];
            var nodeIds = request.NodeIds?.ToHashSet() ?? [];

            // Разделение доступа по спейсам: непустой SpaceIds ограничивает лукап
            // этими спейсами, пустой/отсутствующий — весь тенант (контракт BFF).
            var spaceIds = request.SpaceIds?.ToHashSet() ?? [];

            var funnels = new Dictionary<Guid, string>();
            var flows = new Dictionary<Guid, string>();
            var nodes = new Dictionary<Guid, string>();
            var tags = new Dictionary<Guid, string>();

            if (funnelIds.Count > 0 || flowIds.Count > 0 || nodeIds.Count > 0)
            {
                // Флоу и ноды вложены в документ воронки, отдельных коллекций у них нет —
                // один скан воронок закрывает все три словаря. Скоуп по спейсам уходит
                // в запрос: вне скоупа — воронка целиком, вместе с её флоу и нодами.
                var documents = await funnelsRepository.GetFunnels(request.TenantId, spaceIds, null, ct);

                foreach (var document in documents)
                {
                    if (funnelIds.Contains(document.Id))
                        funnels[document.Id] = document.Name;

                    foreach (var flow in document.Flows)
                    {
                        if (flowIds.Contains(flow.Id))
                            flows[flow.Id] = flow.Name;

                        if (nodeIds.Count == 0)
                            continue;

                        foreach (var node in flow.Nodes)
                            if (nodeIds.Contains(node.Id))
                                nodes[node.Id] = node.Data.Label;
                    }
                }
            }

            if (request.TagIds is { Count: > 0 })
            {
                var tenantTags = await tenantTagsRepository.GetByIds(request.TenantId, request.TagIds);
                foreach (var tenantTag in tenantTags)
                {
                    // Спейсы тега — из usages; после удаления воронок они могут быть
                    // шире фактических (см. GetTagsByTenant), для лукапа имён приемлемо.
                    if (spaceIds.Count > 0 && !tenantTag.Usages.Any(u => spaceIds.Contains(u.SpaceId)))
                        continue;

                    tags[tenantTag.TagId] = tenantTag.TagName;
                }
            }

            return new LookupResponseDto(funnels, flows, nodes, tags);
        }
        #endregion

        // Маркеры вставки из буфера: у скопированного экшена/пуша PresetId — новый id,
        // сгенерированный фронтом (пресета с ним ещё нет), SourcePresetId — оригинал.
        // Клоны материализуются ДО записи флоу в Mongo: воронка может быть активной, и
        // сохранённая раньше времени нода дала бы отправку по несуществующему пресету.
        // Обратной записи нет: PresetId уже новый, а SourcePresetId в документ не маппится
        // и испаряется при сохранении. Ретрай сейва безопасен: id клонов зафиксированы
        // фронтом, повтор для tgengine — no-op (duplicate key = «уже склонировано»).
        private async Task MaterializeCopiedPresets(Guid funnelId, Flow flow, CancellationToken ct)
        {
            var markers = new List<(Guid NewPresetId, Guid SourcePresetId)>();

            foreach (var node in flow.Nodes)
            {
                switch (node.Data)
                {
                    case SendPresetNodeData sendPreset:
                        CollectMarkers(sendPreset.Actions?.Select(a => (a.PresetId, a.SourcePresetId)), markers);
                        CollectMarkers(sendPreset.Pushes?.Select(p => (p.PresetId, p.SourcePresetId)), markers);
                        break;

                    case AiReplyNodeData aiReply:
                        CollectMarkers(aiReply.Pushes?.Select(p => (p.PresetId, p.SourcePresetId)), markers);
                        break;
                }
            }

            if (markers.Count == 0)
                return;

            if (markers.Any(m => m.NewPresetId == Guid.Empty || m.SourcePresetId == Guid.Empty))
                throw new FlowValidationException("Copied action must carry non-empty presetId and sourcePresetId.");

            if (markers.Any(m => m.NewPresetId == m.SourcePresetId))
                throw new FlowValidationException("Copied action presetId must differ from sourcePresetId.");

            // Точные дубли пар схлопываем (повторный сейв может прислать то же самое),
            // а один новый id на разные источники — конфликт запроса.
            var items = markers
                .Distinct()
                .Select(m => new ClonePresetItemDto(m.SourcePresetId, m.NewPresetId, TargetFolderId: null))
                .ToList();

            if (items.DistinctBy(i => i.NewPresetId).Count() != items.Count)
                throw new FlowValidationException("Same presetId is used for different source presets.");

            var funnel = await funnelsRepository.Get(funnelId);

            // TargetFolderId = null — клон ложится в папку оригинала; tgengine при этом
            // требует, чтобы источник был из этой же воронки: вставка между воронками
            // не поддерживается, отказ придёт как TgEngineRejectedException → 400.
            await tgEngineClient.ClonePresets(funnel.TenantId, funnel.SpaceId, funnelId, items, ct);

            logger.LogInformation(
                "Materialized {Count} copied preset(s) for funnel {FunnelId}", items.Count, funnelId);
        }

        private static void CollectMarkers(
            IEnumerable<(Guid PresetId, Guid? SourcePresetId)>? actions,
            List<(Guid NewPresetId, Guid SourcePresetId)> markers)
        {
            foreach (var (presetId, sourcePresetId) in actions ?? [])
                if (sourcePresetId.HasValue)
                    markers.Add((presetId, sourcePresetId.Value));
        }

        // Повисшие грани (source/target указывает на несуществующую ноду) вычищаем при
        // сохранении: редактор их не отрисовывает и удалить через UI не даёт, но исправно
        // шлёт обратно с каждым сейвом, а рантайм по такой грани честно переходит и роняет
        // лида в Error с «Target node not found» (инцидент 2026-09-11 — Split на удалённую
        // ноду). Чистим до валидации условий: невидимая пользователю condition-грань не
        // должна блокировать сохранение флоу.
        private void RemoveOpenEdges(Guid funnelId, Flow flow)
        {
            var nodeIds = flow.Nodes.Select(n => n.Id).ToHashSet();

            var openEdges = flow.Edges
                .Where(e => !nodeIds.Contains(e.Source) || !nodeIds.Contains(e.Target))
                .ToList();

            foreach (var edge in openEdges)
            {
                flow.Edges.Remove(edge);
                logger.LogWarning(
                    "Removed open {EdgeType} edge {EdgeId} ({Source} -> {Target}) from flow '{FlowId}' of funnel '{FunnelId}' on save",
                    edge.GetType().Name, edge.Id, edge.Source, edge.Target, flow.Id, funnelId);
            }
        }

        // Имя пишется с Trim: уникальный индекс сравнивает строки как есть, и хвостовой
        // пробел обошёл бы уникальность.
        private static string NormalizeName(string? name)
        {
            var normalized = name?.Trim();
            if (string.IsNullOrEmpty(normalized))
                throw new FunnelValidationException("Funnel name must not be empty.");
            return normalized;
        }

        // Имя системной воронки-образца зарезервировано: copy-to-tenant ищет источник по нему
        // среди всех воронок системы, и вторая воронка с таким именем подменила бы образец.
        // Без учёта регистра — как уникальный индекс имён.
        private static bool IsReservedName(string normalizedName) =>
            string.Equals(normalizedName, uniqueFunnelName, StringComparison.OrdinalIgnoreCase);

        private static string NormalizeNewName(string? name)
        {
            var normalized = NormalizeName(name);
            if (IsReservedName(normalized))
                throw new FunnelValidationException($"Funnel name '{normalized}' is reserved.");
            return normalized;
        }

        private const int TagNameMaxLength = 64;

        // Длина проверяется после Trim — в базу пишется именно обрезанное имя.
        private static string NormalizeTagName(string? name)
        {
            var normalized = name?.Trim();
            if (string.IsNullOrEmpty(normalized))
                throw new FunnelValidationException("Tag name must not be empty.");
            if (normalized.Length > TagNameMaxLength)
                throw new FunnelValidationException($"Tag name must not exceed {TagNameMaxLength} characters.");
            return normalized;
        }

        // Вырезает campaign-условия из деревьев condition-граней; возвращает число вырезанных.
        // Грань остаётся condition-гранью: разметка графа, Order и прочие условия сохраняются,
        // пользователь перенацеливает её на кампании нового спейса. Опустевшие группы
        // схлопываются; если условий не осталось вовсе, корнем становится пустая or-группа —
        // рантайм трактует её как «никогда не совпадает» (Any по пустому списку), то есть ветка
        // ведёт себя ровно как вело бы условие с кампаниями чужого спейса, а валидатор при
        // первом же сохранении флоу потребует заполнить условие заново.
        private static int StripCampaignConditions(IEnumerable<FlowDocument> flows)
        {
            var removed = 0;

            LeadConditionDocument? Prune(LeadConditionDocument condition)
            {
                switch (condition)
                {
                    case CampaignConditionDocument:
                        removed++;
                        return null;

                    case AndGroupDocument andGroup:
                        var andChildren = andGroup.Children
                            .Select(Prune)
                            .OfType<LeadConditionDocument>()
                            .ToList();
                        return andChildren.Count > 0
                            ? new AndGroupDocument { Children = andChildren }
                            : null;

                    case OrGroupDocument orGroup:
                        var orChildren = orGroup.Children
                            .Select(Prune)
                            .OfType<LeadConditionDocument>()
                            .ToList();
                        return orChildren.Count > 0
                            ? new OrGroupDocument { Children = orChildren }
                            : null;

                    default:
                        return condition;
                }
            }

            foreach (var flow in flows)
            {
                flow.Edges = flow.Edges
                    .Select(e => e is ConditionEdgeDocument conditionEdge
                        ? conditionEdge with
                        {
                            // Легаси-грань без условия остаётся без условия — как у оригинала.
                            Condition = conditionEdge.Condition is null
                                ? null
                                : Prune(conditionEdge.Condition) ?? new OrGroupDocument { Children = [] }
                        }
                        : e)
                    .ToList();
            }

            return removed;
        }

        // Все id тегов, на которые ссылается воронка: список тегов, ManageTag-экшены,
        // tags-условия condition-граней.
        private static HashSet<Guid> CollectTagIds(FunnelDocument funnel)
        {
            var ids = funnel.Tags.Select(t => t.Id).ToHashSet();

            void Walk(LeadConditionDocument? condition)
            {
                switch (condition)
                {
                    case TagsConditionDocument tagsCondition:
                        ids.UnionWith(tagsCondition.Values);
                        break;
                    case AndGroupDocument andGroup:
                        foreach (var child in andGroup.Children)
                            Walk(child);
                        break;
                    case OrGroupDocument orGroup:
                        foreach (var child in orGroup.Children)
                            Walk(child);
                        break;
                }
            }

            foreach (var flow in funnel.Flows)
            {
                foreach (var node in flow.Nodes)
                {
                    if (node.Data is not ManageTagNodeDataDocument manageTag)
                        continue;

                    foreach (var action in manageTag.Actions)
                    {
                        ids.Add(action.TagId);
                        if (action.ReplacementTagId is { } replacementTagId)
                            ids.Add(replacementTagId);
                    }
                }

                foreach (var edge in flow.Edges)
                    if (edge is ConditionEdgeDocument conditionEdge)
                        Walk(conditionEdge.Condition);
            }

            ids.Remove(Guid.Empty);
            return ids;
        }

        // Пересоздаёт теги источника в целевом тенанте по имени (CreateIfNeed дедуплицирует по
        // имени и регистрирует usage копии); возвращает карту id источника → id целевого тенанта.
        // Теги без документа в tenant_tags (имени нет) в карту не попадают.
        private async Task<IReadOnlyDictionary<Guid, Guid>> CloneTagsToTenant(
            FunnelDocument source, Guid targetTenantId, Guid targetSpaceId, Guid copyId)
        {
            var tagMap = new Dictionary<Guid, Guid>();

            var sourceTagIds = CollectTagIds(source);
            if (sourceTagIds.Count == 0)
                return tagMap;

            var sourceTags = await tenantTagsRepository.GetByIds(source.TenantId, sourceTagIds);
            foreach (var tag in sourceTags)
            {
                var (targetTagId, _) = await tenantTagsRepository.CreateIfNeed(
                    targetTenantId, targetSpaceId, copyId, tag.TagName);
                tagMap[tag.TagId] = targetTagId;
            }

            return tagMap;
        }

        // Переписывает id тегов в tags-условиях дерева; прочие условия и структура групп — как есть.
        private static LeadConditionDocument RemapConditionTags(LeadConditionDocument condition, Func<Guid, Guid> remap) =>
            condition switch
            {
                TagsConditionDocument tagsCondition => tagsCondition with
                {
                    Values = tagsCondition.Values.Select(remap).ToList()
                },
                AndGroupDocument andGroup => new AndGroupDocument
                {
                    Children = andGroup.Children.Select(c => RemapConditionTags(c, remap)).ToList()
                },
                OrGroupDocument orGroup => new OrGroupDocument
                {
                    Children = orGroup.Children.Select(c => RemapConditionTags(c, remap)).ToList()
                },
                _ => condition
            };


        // Порядок пресетов в папке — сортировка tgengine по Id (GuidV7, время создания).
        // Guid.CreateVersion7 монотонен только с точностью до миллисекунды (остальные биты
        // случайны), поэтому новые id генерируются пачкой, сортируются и раздаются исходным
        // пресетам по возрастанию их id. Guid.CompareTo совпадает с порядком Mongo
        // (GuidRepresentation.Standard — побайтовое сравнение в RFC-порядке).
        private static Dictionary<Guid, Guid> BuildOrderedPresetMap(IEnumerable<Guid> sourcePresetIds)
        {
            var sourceIds = sourcePresetIds.Distinct().Order().ToList();

            var newIds = new List<Guid>(sourceIds.Count);
            for (var i = 0; i < sourceIds.Count; i++)
                newIds.Add(Guid.CreateVersion7());
            newIds.Sort();

            var map = new Dictionary<Guid, Guid>(sourceIds.Count);
            for (var i = 0; i < sourceIds.Count; i++)
                map[sourceIds[i]] = newIds[i];
            return map;
        }

        // «Имя (копия)», при занятости — «Имя (копия 2)», «(копия 3)»… takenNames — имена
        // спейса, куда создаётся копия (при кросс-спейс копии это не спейс источника).
        private static string PickCopyName(string sourceName, IReadOnlySet<string> takenNames)
        {
            var baseName = $"{sourceName.Trim()} (копия";
            var candidate = $"{baseName})";
            for (var i = 2; takenNames.Contains(candidate); i++)
                candidate = $"{baseName} {i})";

            return candidate;
        }

        private async Task RefreshCache(Guid funnelId)
        {
            var document = await funnelsRepository.Get(funnelId);
            runtimeSupervisor.NotifyUpdated(document.ToDto(await tagResolver.Resolve(document)));
        }
    }
}