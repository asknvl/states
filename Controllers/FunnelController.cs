using Microsoft.AspNetCore.Mvc;
using states.Dtos.Folders;
using states.Dtos.Funnels;
using states.Dtos.Funnels.Examples;
using states.Dtos.Nodes;
using states.Services.FunnelService.Application;
using Swashbuckle.AspNetCore.Annotations;
using Swashbuckle.AspNetCore.Filters;

namespace states.Controllers
{
    [ApiController]
    [Route("/funnels")]
    public class FunnelController : ControllerBase
    {
        private readonly IFunnelsApplicationService funnelsApplicationService;
        private readonly ILogger<FunnelController> logger;

        public FunnelController(
            IFunnelsApplicationService funnelsApplicationService,
            ILogger<FunnelController> logger)
        {
            this.funnelsApplicationService = funnelsApplicationService;
            this.logger = logger;
        }

        #region funnel

        [HttpPost]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Creates a new funnel")]
        [SwaggerRequestExample(typeof(FunnelDto), typeof(FunnelCreateExample))]
        [ProducesResponseType(typeof(FunnelDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Create([FromBody] FunnelCreateDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.Create(dto, ct);
            return Ok(result);
        }

        [HttpPost("{funnelId:guid}/copy")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Creates a full copy of a funnel, optionally into another space of the tenant",
            Description = "The source funnel is resolved by (tenantId, spaceId, funnelId) — a mismatch returns 404. targetSpaceId selects the space the copy is created in (defaults to the source space). Copies flows, folders, tags, variables and settings; presets are cloned in tgengine under new ids without re-uploading media. The copy inherits the source's active state. Without a name the copy gets the source name with a unique «(копия N)» suffix. Campaign conditions of a cross-space copy keep source-space campaign ids and never match in the target space.")]
        [ProducesResponseType(typeof(FunnelDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Copy([FromRoute] Guid funnelId, [FromBody] FunnelCopyDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.Copy(funnelId, dto, ct);
            return Ok(result);
        }

        [HttpPost("copy-to-tenant")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Creates a fully independent copy of the system sample funnel in a tenant/space",
            Description = "The source is the system sample funnel, found among all funnels of the system by its reserved name; its tenant, space and id are taken from the found document (404 if it does not exist). The reserved name cannot be used by any other funnel (create/copy/rename returns 400). name is required; if it is taken in the target space — 409. Copies flows, folders, tags (re-created by name in the target tenant), variables and settings. Presets are cloned with physical copies of all media files, so the copy shares nothing with the source. Campaign conditions are removed when the target space differs (campaign ids are space-scoped). presetAuthorId/presetAuthorName (optional, null by default) are set as-is on every cloned preset; when omitted, cloned presets have no author.")]
        [ProducesResponseType(typeof(FunnelDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> CopyToTenant([FromBody] SampleFunnelCopyDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.CopyToTenant(dto, ct);
            return Ok(result);
        }

        [HttpPost("{funnelId:guid}/presets/import")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Imports visible preset folders from another funnel",
            Description = "Copies the selected visible (operator template) folders of the source funnel into this funnel together with their presets; media are not re-uploaded. Empty folderIds imports all visible folders. The source funnel is resolved by (tenantId, spaceId, sourceFunnelId); the target funnel must belong to the same tenant (its space may differ). Importing the same source folder into a funnel twice returns 409.")]
        [ProducesResponseType(typeof(ImportPresetFoldersResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> ImportPresetFolders([FromRoute] Guid funnelId, [FromBody] ImportPresetFoldersDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.ImportPresetFolders(funnelId, dto, ct);
            return Ok(result);
        }

        [HttpPut("{funnelId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Updates funnel metadata")]
        [ProducesResponseType(typeof(FunnelDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Update([FromRoute] Guid funnelId, [FromBody] FunnelUpdateDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.Update(funnelId, dto, ct);
            return Ok(result);
        }

        [HttpGet("{funnelId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Gets a funnel by id")]
        [ProducesResponseType(typeof(Funnel), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Get([FromRoute] Guid funnelId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.Get(funnelId, ct);
            return Ok(result);
        }

        [HttpGet]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Gets funnels in the given space scope, optionally filtered by bot",
            Description = "Ordered by creation date, newest first. Non-empty spaceIds restricts the result to funnels of those spaces (access scoping); " +
                          "empty means the whole tenant. Access rights are not validated by this service — the caller " +
                          "passes the user's allowed spaces. " +
                          "The single spaceId parameter is deprecated: it is honored as a one-element scope when spaceIds is absent.")]
        [ProducesResponseType(typeof(IReadOnlyCollection<FunnelDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Get(
            [FromQuery] Guid tenantId,
            [FromQuery] List<Guid>? spaceIds,
            [FromQuery] Guid? spaceId,
            [FromQuery] Guid? botId,
            CancellationToken ct)
        {
            var result = await funnelsApplicationService.Get(tenantId, ResolveSpaceScope(spaceIds, spaceId), botId, ct);
            return Ok(result);
        }

        [HttpGet("short")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Gets short funnel list in the given space scope",
            Description = "Ordered by creation date, newest first. Non-empty spaceIds restricts the result to funnels of those spaces (access scoping); " +
                          "empty means the whole tenant. Access rights are not validated by this service — the caller " +
                          "passes the user's allowed spaces. " +
                          "The single spaceId parameter is deprecated: it is honored as a one-element scope when spaceIds is absent.")]
        [ProducesResponseType(typeof(IReadOnlyCollection<FunnelShortDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetShort(
            [FromQuery] Guid tenantId,
            [FromQuery] List<Guid>? spaceIds,
            [FromQuery] Guid? spaceId,
            CancellationToken ct)
        {
            var result = await funnelsApplicationService.GetShort(tenantId, ResolveSpaceScope(spaceIds, spaceId), ct);
            return Ok(result);
        }

        // Легаси-мост: UI пока шлёт одиночный spaceId. В отличие от /tags, здесь он всегда
        // применялся как честный Eq-фильтр, поэтому проходит как есть, одноэлементным скоупом.
        // Валидация скоупа (tenantId, пустые guid'ы) — в апп-слое, наружу 400 через мидлвар;
        // легаси spaceId=Guid.Empty теперь тоже 400 (раньше — Eq по пустому, пустой список).
        private static List<Guid> ResolveSpaceScope(List<Guid>? spaceIds, Guid? spaceId)
        {
            if (spaceIds is { Count: > 0 })
                return spaceIds.Distinct().ToList();

            if (spaceId is { } legacy)
                return [legacy];

            return [];
        }

        [HttpPatch("{funnelId:guid}/active")]
        [SwaggerOperation(Summary = "Sets the active state of a funnel")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SetIsActive([FromRoute] Guid funnelId, [FromBody] bool isActive, CancellationToken ct)
        {
            await funnelsApplicationService.SetIsActive(funnelId, isActive, ct);
            return NoContent();
        }

        [HttpPatch("{funnelId:guid}/translator")]
        [SwaggerOperation(Summary = "Sets the translator state of a funnel")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SetIsTranslatorOn([FromRoute] Guid funnelId, [FromBody] SetTranslatorRequest request, CancellationToken ct)
        {
            await funnelsApplicationService.SetIsTranslatorOn(funnelId, request.IsInputTranslatorOn, request.IsOutputTranslatorOn, ct);
            return NoContent();
        }

        [HttpPatch("{funnelId:guid}/recognition")]
        [SwaggerOperation(Summary = "Sets the recognition settings of a funnel")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SetRecognition([FromRoute] Guid funnelId, [FromBody] SetRecognitionRequest request, CancellationToken ct)
        {
            await funnelsApplicationService.SetRecognition(funnelId, request.PhotoRecognition, request.VideoRecognition, request.VoiceRecognition, ct);
            return NoContent();
        }

        [HttpPatch("{funnelId:guid}/delays")]
        [SwaggerOperation(Summary = "Sets the read and reply delays of a funnel")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SetDelays([FromRoute] Guid funnelId, [FromBody] SetDelaysRequest request, CancellationToken ct)
        {
            await funnelsApplicationService.SetDelays(funnelId, request.ReadDelay, request.ReplyDelay, ct);
            return NoContent();
        }

        [HttpPatch("{funnelId:guid}/ai-models")]
        [SwaggerOperation(Summary = "Sets the AI model presets and temperature of a funnel")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SetAiModels([FromRoute] Guid funnelId, [FromBody] SetAiModelsRequest request, CancellationToken ct)
        {
            await funnelsApplicationService.SetAiModels(funnelId, request.AiRouterModelPresetId, request.AiReplyModelPresetId, request.AiReplyTemperature, ct);
            return NoContent();
        }

        [HttpPatch("{funnelId:guid}/ai-prompts")]
        [SwaggerOperation(Summary = "Sets the AI prompt fields of a funnel")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SetAiPrompts([FromRoute] Guid funnelId, [FromBody] SetAiPromptsRequest request, CancellationToken ct)
        {
            await funnelsApplicationService.SetAiPrompts(funnelId, request.GlobalLegend, request.Restrictions, request.ResponseStyle, ct);
            return NoContent();
        }

        #endregion

        #region flows

        [HttpGet("{funnelId:guid}/flows/{flowId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Gets a flow by id")]
        [ProducesResponseType(typeof(Flow), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetFlow([FromRoute] Guid funnelId, [FromRoute] Guid flowId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.GetFlow(funnelId, flowId, ct);
            return Ok(result);
        }

        [HttpGet("{funnelId:guid}/flows/short")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Gets short flow list for a funnel")]
        [ProducesResponseType(typeof(IReadOnlyCollection<FlowShortDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetFlowsShort([FromRoute] Guid funnelId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.GetFlowsShort(funnelId, ct);
            return Ok(result);
        }

        [HttpPost("{funnelId:guid}/flows")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Adds a flow to a funnel")]
        [SwaggerRequestExample(typeof(Flow), typeof(FlowExample))]
        [ProducesResponseType(typeof(Flow), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> AddFlow([FromRoute] Guid funnelId, [FromBody] Flow flow, CancellationToken ct)
        {
            var result = await funnelsApplicationService.AddFlow(funnelId, flow, ct);
            return Ok(result);
        }

        [HttpPut("{funnelId:guid}/flows/{flowId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Updates a flow in a funnel")]
        [SwaggerRequestExample(typeof(Flow), typeof(FlowExample))]
        [ProducesResponseType(typeof(Flow), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> UpdateFlow([FromRoute] Guid funnelId, [FromRoute] Guid flowId, [FromBody] Flow flow, CancellationToken ct)
        {
            var result = await funnelsApplicationService.UpdateFlow(funnelId, flow with { Id = flowId }, ct);
            return Ok(result);
        }

        [HttpGet("{funnelId:guid}/flows/{flowId:guid}/nodes/short")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Gets short node list for a flow")]
        [ProducesResponseType(typeof(IReadOnlyCollection<NodeShortDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetNodesShort([FromRoute] Guid funnelId, [FromRoute] Guid flowId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.GetNodesShort(funnelId, flowId, ct);
            return Ok(result);
        }

        [HttpDelete("{funnelId:guid}/flows/{flowId:guid}")]
        [SwaggerOperation(Summary = "Removes a flow from a funnel")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RemoveFlow([FromRoute] Guid funnelId, [FromRoute] Guid flowId, CancellationToken ct)
        {
            await funnelsApplicationService.RemoveFlow(funnelId, flowId, ct);
            return NoContent();
        }

        #endregion

        #region tags

        [HttpGet("{funnelId:guid}/tags")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Gets all tags of a funnel")]
        [ProducesResponseType(typeof(IReadOnlyCollection<Tag>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetTags([FromRoute] Guid funnelId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.GetTagsByFunnel(funnelId, ct);
            return Ok(result);
        }

        [HttpPost("{funnelId:guid}/tags")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Adds a tag to a funnel", Description = "Tag name is trimmed; it must be non-empty and at most 64 characters.")]
        [ProducesResponseType(typeof(IReadOnlyList<Tag>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> AddTag([FromRoute] Guid funnelId, [FromBody] TagCreateDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.AddTag(funnelId, dto.Name, ct);
            return Ok(result);
        }

        [HttpPatch("{funnelId:guid}/tags/{tagId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Updates a tag in a funnel", Description = "Tag name is trimmed; it must be non-empty and at most 64 characters.")]
        [ProducesResponseType(typeof(IReadOnlyList<Tag>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> UpdateTag([FromRoute] Guid funnelId, [FromRoute] Guid tagId, [FromBody] TagUpdateDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.UpdateTag(funnelId, tagId, dto.Name, ct);
            return Ok(result);
        }

        [HttpDelete("{funnelId:guid}/tags/{tagId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Removes a tag from a funnel")]
        [ProducesResponseType(typeof(IReadOnlyList<Tag>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RemoveTag([FromRoute] Guid funnelId, [FromRoute] Guid tagId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.RemoveTag(funnelId, tagId, ct);
            return Ok(result);
        }

        #endregion

        #region variables

        [HttpGet("{funnelId:guid}/variables")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Gets all variables of a funnel")]
        [ProducesResponseType(typeof(IReadOnlyCollection<FunnelVariable>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetVariables([FromRoute] Guid funnelId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.GetVariables(funnelId, ct);
            return Ok(result);
        }

        [HttpPost("{funnelId:guid}/variables")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Adds a variable to a funnel")]
        [ProducesResponseType(typeof(IReadOnlyList<FunnelVariable>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> AddVariable([FromRoute] Guid funnelId, [FromBody] VariableCreateDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.AddVariable(funnelId, dto.Macros, dto.Value, ct);
            return Ok(result);
        }

        [HttpPatch("{funnelId:guid}/variables/{variableId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Updates a variable in a funnel")]
        [ProducesResponseType(typeof(IReadOnlyList<FunnelVariable>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> UpdateVariable([FromRoute] Guid funnelId, [FromRoute] Guid variableId, [FromBody] VariableUpdateDto dto, CancellationToken ct)
        {
            var result = await funnelsApplicationService.UpdateVariable(funnelId, variableId, dto.Macros, dto.Value, ct);
            return Ok(result);
        }

        [HttpDelete("{funnelId:guid}/variables/{variableId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Removes a variable from a funnel")]
        [ProducesResponseType(typeof(IReadOnlyList<FunnelVariable>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RemoveVariable([FromRoute] Guid funnelId, [FromRoute] Guid variableId, CancellationToken ct)
        {
            var result = await funnelsApplicationService.RemoveVariable(funnelId, variableId, ct);
            return Ok(result);
        }

        #endregion

        #region lookup

        [HttpPost("lookup")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Resolves entity names (funnels, flows, nodes, tags) by ids",
            Description = "Ids that are not found are omitted from the dictionaries. Non-empty SpaceIds restricts the lookup to those spaces (access scoping); empty means the whole tenant. Space names themselves are not resolved by this service.")]
        [ProducesResponseType(typeof(LookupResponseDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetLookupData([FromBody] LookupRequestDto request, CancellationToken ct)
        {
            var result = await funnelsApplicationService.GetLookupData(request, ct);
            return Ok(result);
        }

        #endregion
    }
}