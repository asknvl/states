using Microsoft.AspNetCore.Mvc;
using states.Dtos.Funnels;
using states.Services.FunnelService.Application;
using Swashbuckle.AspNetCore.Annotations;

namespace states.Controllers
{
    [ApiController]
    [Route("/tags")]
    public class TagsController(IFunnelsApplicationService funnelsApplicationService) : ControllerBase
    {
        [HttpGet]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Gets tags available in the given space scope",
            Description = "Non-empty spaceIds restricts the result to tags used by funnels of those spaces (access scoping); " +
                          "empty means the whole tenant. Access rights are not validated by this service — the caller passes " +
                          "the user's allowed spaces. The result is sorted by name. " +
                          "The single spaceId parameter is deprecated: it is honored as a one-element scope when spaceIds is absent.")]
        [ProducesResponseType(typeof(IReadOnlyCollection<Tag>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetTagsByTenant(
            [FromQuery] Guid tenantId,
            [FromQuery] List<Guid>? spaceIds,
            [FromQuery] Guid? spaceId,
            CancellationToken ct)
        {
            if (tenantId == Guid.Empty)
                return Problem(detail: "tenantId is required.", statusCode: StatusCodes.Status400BadRequest);

            if (spaceIds is { Count: > 0 } && spaceIds.Contains(Guid.Empty))
                return Problem(detail: "spaceIds must not contain an empty guid.", statusCode: StatusCodes.Status400BadRequest);

            // Легаси-мост: UI пока шлёт одиночный spaceId. Guid.Empty в нём трактуем как
            // «весь тенант», а не 400 — до этой версии параметр игнорировался, и старый
            // клиент не должен внезапно начать получать ошибки.
            List<Guid> scope;
            if (spaceIds is { Count: > 0 })
                scope = spaceIds.Distinct().ToList();
            else if (spaceId is { } legacy && legacy != Guid.Empty)
                scope = [legacy];
            else
                scope = [];

            var result = await funnelsApplicationService.GetTagsByTenant(tenantId, scope, ct);
            return Ok(result);
        }
    }
}
