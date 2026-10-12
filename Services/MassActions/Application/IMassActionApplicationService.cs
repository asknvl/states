using states.Dtos.MassActions;

namespace states.Services.MassActions.Application;

public interface IMassActionApplicationService
{
    Task<MassActionJobDto> CreateJob(CreateMassActionJobDto dto, CancellationToken ct);

    // Пер-джобные операции скоупятся спейсом задания: несовпадение spaceId неотличимо
    // от несуществующего задания (404).
    Task<MassActionJobDto> GetJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct);
    Task<MassActionJobDto> PauseJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct);
    Task<MassActionJobDto> ResumeJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct);

    /// <summary>Отмена: Cancelled + удаление всех целей. Уже применённые изменения не откатываются.</summary>
    Task<MassActionJobDto> CancelJob(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct);

    /// <summary>«Повторить упавшие»: Failed-цели → Pending, Completed-задание возвращается в InProgress.</summary>
    Task<MassActionJobDto> RetryFailed(Guid tenantId, Guid spaceId, Guid jobId, CancellationToken ct);

    Task<MassActionJobsDto> SearchJobs(SearchMassActionJobsRequestDto request, CancellationToken ct);
    Task<MassActionTargetsDto> SearchTargets(SearchMassActionTargetsRequestDto request, CancellationToken ct);
}
