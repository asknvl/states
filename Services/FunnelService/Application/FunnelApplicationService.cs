using states.Dtos.Funnels;
using states.Dtos.Nodes;
using states.Exceptions;
using states.Mongo.Documents;
using states.Mongo.Mappers;
using states.Mongo.Repositories;

namespace states.Services.FunnelService.Application
{
    public class FunnelApplicationService : IFunnelsApplicationService
    {
        private readonly IFunnelsRepository funnelsRepository;
        private readonly IFunnelRuntimeSupervisor runtimeSupervisor;
        private readonly IFoldersRepository foldersRepository;
        private readonly ITenantTagsRepository tenantTagsRepository;
        private readonly FunnelTagResolver tagResolver;
        private readonly IConfiguration configuration;
        private readonly ILogger<FunnelApplicationService> logger;

        public FunnelApplicationService(
            IFunnelsRepository repository,
            IFunnelRuntimeSupervisor runtimeSupervisor,
            IFoldersRepository foldersRepository,
            ITenantTagsRepository tenantTagsRepository,
            FunnelTagResolver tagResolver,
            IConfiguration configuration,
            ILogger<FunnelApplicationService> logger)
        {
            this.funnelsRepository = repository;
            this.runtimeSupervisor = runtimeSupervisor;
            this.foldersRepository = foldersRepository;
            this.tenantTagsRepository = tenantTagsRepository;
            this.tagResolver = tagResolver;
            this.configuration = configuration;
            this.logger = logger;
        }

        #region funnels
        public async Task<FunnelDto> Create(FunnelCreateDto dto, CancellationToken ct)
        {
            var funnel = dto.ToDocument();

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

        public async Task<FunnelDto> Update(Guid funnelId, FunnelUpdateDto dto, CancellationToken ct)
        {
            await funnelsRepository.UpdateMetadata(funnelId, dto.Name, dto.Description, ct);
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
                name.Trim());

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
            var funnel = await funnelsRepository.Get(funnelId);
            if (funnel.Tags.All(t => t.Id != tagId))
                throw new KeyNotFoundException($"Tag with id '{tagId}' was not found in funnel '{funnelId}'.");

            await tenantTagsRepository.UpdateTenantTagName(funnel.TenantId, tagId, name.Trim());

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

            var document = flow.ToDocument();
            await funnelsRepository.AddFlow(funnelId, document, ct);
            await RefreshCache(funnelId);
            return document.ToDto();
        }

        public async Task<Flow> UpdateFlow(Guid funnelId, Flow flow, CancellationToken ct)
        {
            RemoveOpenEdges(funnelId, flow);
            ConditionValidator.Validate(flow);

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

        private async Task RefreshCache(Guid funnelId)
        {
            var document = await funnelsRepository.Get(funnelId);
            runtimeSupervisor.NotifyUpdated(document.ToDto(await tagResolver.Resolve(document)));
        }
    }
}