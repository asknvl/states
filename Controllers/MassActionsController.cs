using Microsoft.AspNetCore.Mvc;
using states.Dtos.MassActions;
using states.Dtos.MassActions.Examples;
using states.Services.MassActions.Application;
using Swashbuckle.AspNetCore.Annotations;
using Swashbuckle.AspNetCore.Filters;

namespace states.Controllers
{
    [ApiController]
    [Route("/mass-actions")]
    public class MassActionsController : ControllerBase
    {
        private readonly IMassActionApplicationService massActionApplicationService;

        public MassActionsController(IMassActionApplicationService massActionApplicationService)
        {
            this.massActionApplicationService = massActionApplicationService;
        }

        [HttpPost]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Creates and starts a mass action job",
            Description = "Resolves the chat selection via tgengine (scope: the job's space + optional bots) using " +
                          "the mass push audience contract: selectAll=true (default) resolves 'defaultFilter' or " +
                          "'smartFilter' (passed through opaquely, both null = the whole scope) minus 'excludeChatIds'; " +
                          "selectAll=false takes 'includeChatIds' only (hand-picked in the UI, ids outside the scope " +
                          "are silently dropped). The matched chats are snapshotted as targets and execution starts " +
                          "immediately. " +
                          "Changes are any combination of: move (setPosition | repeatCurrentNode | nextNode), " +
                          "status (Manual | Finished | Waiting | Nothing), removeTagIds/addTags, markRead — " +
                          "applied per lead in this order; chats without a lead state are skipped. " +
                          "One running job per space (409 otherwise). 'idempotencyKey' (client-generated, " +
                          "reused on retries of the same request) makes creation idempotent."
        )]
        [SwaggerRequestExample(typeof(CreateMassActionJobDto), typeof(CreateMassActionJobExamples))]
        [ProducesResponseType(typeof(MassActionJobDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> Create(
            [FromBody] CreateMassActionJobDto dto,
            CancellationToken ct = default)
        {
            var job = await massActionApplicationService.CreateJob(dto, ct);
            return Ok(job);
        }

        [HttpGet("{tenantId:guid}/spaces/{spaceId:guid}/jobs/{jobId:guid}")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Gets a mass action job with progress",
            Description = "O(1): counters come from the job document. The UI polls this while the job is InProgress; " +
                          "'waitingReason'='outbox' means the job is throttled to protect live traffic. " +
                          "A space mismatch is indistinguishable from a missing job (404)."
        )]
        [ProducesResponseType(typeof(MassActionJobDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Get(
            [FromRoute] Guid tenantId,
            [FromRoute] Guid spaceId,
            [FromRoute] Guid jobId,
            CancellationToken ct = default)
        {
            var job = await massActionApplicationService.GetJob(tenantId, spaceId, jobId, ct);
            return Ok(job);
        }

        [HttpPost("search")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Lists mass action jobs, newest first",
            Description = "Non-empty spaceIds restricts the result to jobs of those spaces (access scoping, " +
                          "the caller passes the user's allowed spaces); empty means the whole tenant. " +
                          "Non-empty botIds includes jobs targeting any requested bot and jobs targeting all bots " +
                          "in their space (stored with empty botIds). Empty botIds applies no bot filter. " +
                          "Cursor pagination by job id."
        )]
        [ProducesResponseType(typeof(MassActionJobsDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Search(
            [FromBody] SearchMassActionJobsRequestDto request,
            CancellationToken ct = default)
        {
            var jobs = await massActionApplicationService.SearchJobs(request, ct);
            return Ok(jobs);
        }

        [HttpPost("{tenantId:guid}/spaces/{spaceId:guid}/jobs/{jobId:guid}/pause")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Pauses an InProgress job",
            Description = "Takes effect within one target per worker replica. Resume with /resume."
        )]
        [ProducesResponseType(typeof(MassActionJobDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Pause(
            [FromRoute] Guid tenantId,
            [FromRoute] Guid spaceId,
            [FromRoute] Guid jobId,
            CancellationToken ct = default)
        {
            var job = await massActionApplicationService.PauseJob(tenantId, spaceId, jobId, ct);
            return Ok(job);
        }

        [HttpPost("{tenantId:guid}/spaces/{spaceId:guid}/jobs/{jobId:guid}/resume")]
        [Produces("application/json")]
        [SwaggerOperation(Summary = "Resumes a paused job")]
        [ProducesResponseType(typeof(MassActionJobDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Resume(
            [FromRoute] Guid tenantId,
            [FromRoute] Guid spaceId,
            [FromRoute] Guid jobId,
            CancellationToken ct = default)
        {
            var job = await massActionApplicationService.ResumeJob(tenantId, spaceId, jobId, ct);
            return Ok(job);
        }

        [HttpPost("{tenantId:guid}/spaces/{spaceId:guid}/jobs/{jobId:guid}/cancel")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Cancels a job and deletes its targets",
            Description = "Already applied changes are NOT rolled back; a target in flight at the moment of " +
                          "cancellation may still be applied but is no longer counted. The job document stays " +
                          "for history."
        )]
        [ProducesResponseType(typeof(MassActionJobDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Cancel(
            [FromRoute] Guid tenantId,
            [FromRoute] Guid spaceId,
            [FromRoute] Guid jobId,
            CancellationToken ct = default)
        {
            var job = await massActionApplicationService.CancelJob(tenantId, spaceId, jobId, ct);
            return Ok(job);
        }

        [HttpPost("{tenantId:guid}/spaces/{spaceId:guid}/jobs/{jobId:guid}/retry-failed")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Re-queues failed targets",
            Description = "Failed targets go back to Pending; a Completed job returns to InProgress and is " +
                          "picked up by the worker again."
        )]
        [ProducesResponseType(typeof(MassActionJobDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> RetryFailed(
            [FromRoute] Guid tenantId,
            [FromRoute] Guid spaceId,
            [FromRoute] Guid jobId,
            CancellationToken ct = default)
        {
            var job = await massActionApplicationService.RetryFailed(tenantId, spaceId, jobId, ct);
            return Ok(job);
        }

        [HttpPost("targets/search")]
        [Produces("application/json")]
        [SwaggerOperation(
            Summary = "Lists targets of a job",
            Description = "Filter by statuses to inspect failures (status=Failed carries the error text) or " +
                          "skipped chats. Cursor pagination by target id."
        )]
        [ProducesResponseType(typeof(MassActionTargetsDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> SearchTargets(
            [FromBody] SearchMassActionTargetsRequestDto request,
            CancellationToken ct = default)
        {
            var targets = await massActionApplicationService.SearchTargets(request, ct);
            return Ok(targets);
        }
    }
}
