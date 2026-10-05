using System.Collections.Concurrent;
using states.Mongo.Documents.MassActions;
using states.Mongo.Repositories;

namespace states.Services.MassActions.Worker;

/// <summary>
/// Исполнение массовых действий. Супервизор раз в поллинг поднимает по одному раннеру на
/// каждое InProgress-задание (до MaxParallelJobs одновременно, старые первыми); раннер в
/// цикле перечитывает статус задания (пауза/отмена срабатывают за одну цель), клеймит цели
/// по одной и держит темп по типу изменений. Реплика-безопасно без lease на задание: клейм
/// и отметка цели атомарны, раннеры одного задания на разных репликах просто делят очередь
/// (глобальный темп = реплики × rate). Зависшие InProgress-цели возвращает reclaim-проход,
/// недоудалённые цели отменённых заданий докатывает janitor — оба в MaintenanceLoop.
/// </summary>
public sealed class MassActionWorkerService : BackgroundService
{
    private const string OutboxWaitingReason = "outbox";

    private readonly IMassActionRepository massActionRepository;
    private readonly IMassActionExecutor executor;
    private readonly IOutboxRepository outboxRepository;
    private readonly ILogger<MassActionWorkerService> logger;

    private readonly TimeSpan pollingInterval = TimeSpan.FromSeconds(3);
    private readonly TimeSpan idleDelay = TimeSpan.FromSeconds(2);
    private readonly TimeSpan maintenanceInterval = TimeSpan.FromMinutes(1);

    // Сколько заданий исполняется одновременно на инстансе (джобы разных тенантов/спейсов
    // не должны часами ждать друг друга, но и выжирать outbox всеми сразу нельзя).
    private readonly int maxParallelJobs;

    // Темп на задание (целей/с): WithMove — движение по воронке (нода может слать сообщения
    // через общий ActionWorker — самый медленный), WithMarkRead — прочитка (HTTP-вызовы
    // tgengine пер-чат), Default — статус/теги (чистые записи Mongo + outbox).
    private readonly double rateDefault;
    private readonly double rateWithMove;
    private readonly double rateWithMarkRead;

    // Backpressure: возраст старейшего документа outbox больше порога — очередь не успевает
    // дренироваться, раннеры ждут, живой трафик не голодает.
    private readonly TimeSpan outboxLagThreshold;

    // Через сколько зависшая InProgress-цель возвращается в Pending (сильно больше худшего
    // одиночного действия — HTTP-таймаут tgengine 30с).
    private readonly TimeSpan claimTimeout;

    private readonly ConcurrentDictionary<Guid, Task> runners = new();

    public MassActionWorkerService(
        IMassActionRepository massActionRepository,
        IMassActionExecutor executor,
        IOutboxRepository outboxRepository,
        IConfiguration configuration,
        ILogger<MassActionWorkerService> logger)
    {
        this.massActionRepository = massActionRepository;
        this.executor = executor;
        this.outboxRepository = outboxRepository;
        this.logger = logger;

        maxParallelJobs = configuration.GetValue("MassActions:MaxParallelJobs", 2);
        rateDefault = configuration.GetValue("MassActions:Rates:Default", 50.0);
        rateWithMove = configuration.GetValue("MassActions:Rates:WithMove", 5.0);
        rateWithMarkRead = configuration.GetValue("MassActions:Rates:WithMarkRead", 20.0);
        outboxLagThreshold = TimeSpan.FromSeconds(configuration.GetValue("MassActions:OutboxLagThresholdSeconds", 30));
        claimTimeout = TimeSpan.FromMinutes(configuration.GetValue("MassActions:ClaimTimeoutMinutes", 2));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "MassActionWorkerService started: MaxParallelJobs={MaxParallelJobs} Rates(Default={RateDefault}/s, WithMove={RateWithMove}/s, WithMarkRead={RateWithMarkRead}/s) OutboxLagThreshold={OutboxLagThreshold}s",
            maxParallelJobs, rateDefault, rateWithMove, rateWithMarkRead, outboxLagThreshold.TotalSeconds);

        _ = MaintenanceLoop(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var active = await massActionRepository.GetActiveJobs(stoppingToken);

                foreach (var job in active) // GetActiveJobs отдаёт от старых к новым
                {
                    if (runners.ContainsKey(job.Id))
                        continue;

                    if (runners.Count >= maxParallelJobs)
                        break;

                    var jobId = job.Id;
                    runners[jobId] = Task.Run(async () =>
                    {
                        try
                        {
                            await RunJob(jobId, stoppingToken);
                        }
                        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                        {
                        }
                        catch (Exception ex)
                        {
                            logger.LogError(ex, "MassAction job runner crashed JobId={JobId}", jobId);
                        }
                        finally
                        {
                            runners.TryRemove(jobId, out _);
                        }
                    }, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error polling active mass action jobs");
            }

            try
            {
                await Task.Delay(pollingInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        logger.LogInformation("MassActionWorkerService stopped");
    }

    private async Task RunJob(Guid jobId, CancellationToken ct)
    {
        var itemDelay = TimeSpan.Zero;
        var waitingReasonSet = false;

        while (!ct.IsCancellationRequested)
        {
            // Статус перечитывается перед каждой целью: пауза/отмена срабатывают максимум
            // через одну цель, с любой реплики
            var job = await massActionRepository.GetJob(jobId, ct);

            if (job is null || job.Status != MassActionJobStatus.InProgress)
                return;

            if (itemDelay == TimeSpan.Zero)
                itemDelay = ComputeItemDelay(job.Changes);

            // Backpressure: очередь outbox отстаёт — ждём, причину видно в UI
            var oldestOutbox = await outboxRepository.GetOldestCreatedAt(ct);
            if (oldestOutbox.HasValue && DateTime.UtcNow - oldestOutbox.Value > outboxLagThreshold)
            {
                if (!waitingReasonSet)
                {
                    await massActionRepository.SetWaitingReason(jobId, OutboxWaitingReason, ct);
                    waitingReasonSet = true;

                    logger.LogWarning(
                        "MassAction job {JobId} throttled: oldest outbox document is {Age:0}s old (threshold {Threshold:0}s)",
                        jobId, (DateTime.UtcNow - oldestOutbox.Value).TotalSeconds, outboxLagThreshold.TotalSeconds);
                }

                await Task.Delay(idleDelay, ct);
                continue;
            }

            if (waitingReasonSet)
            {
                await massActionRepository.SetWaitingReason(jobId, null, ct);
                waitingReasonSet = false;
            }

            var target = await massActionRepository.ClaimNextTarget(jobId, ct);

            if (target is null)
            {
                if (await TryFinalize(job, ct))
                    return;

                // Pending нет, но InProgress ещё есть (другая реплика доделывает или цель
                // ждёт reclaim) — проверяем снова через паузу
                await Task.Delay(idleDelay, ct);
                continue;
            }

            var started = DateTime.UtcNow;

            MassActionTargetStatus outcome;
            string? error = null;

            try
            {
                outcome = await executor.Execute(job, target, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Остановка сервиса: цель остаётся InProgress и вернётся по reclaim
                throw;
            }
            catch (Exception ex)
            {
                // В v1 без классификации: любая ошибка — Failed с текстом, кнопка
                // «повторить упавшие» переводит их обратно в Pending. Если упала сама
                // запись отметки (Mongo недоступна) — цель останется InProgress и
                // вернётся по reclaim, повтор безвреден (no-op-гварды исполнителя).
                outcome = MassActionTargetStatus.Failed;
                error = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;

                logger.LogWarning(ex,
                    "MassAction target failed JobId={JobId} TargetId={TargetId} ChatId={ChatId}",
                    jobId, target.Id, target.ChatId);
            }

            // Гвард по InProgress: переигранная после reclaim цель инкрементирует прогресс
            // ровно один раз
            if (await massActionRepository.FinishTarget(target.Id, outcome, error, ct))
                await massActionRepository.IncProgress(jobId, outcome, ct);

            // Темп: фиксированный интервал на цель минус время самого действия
            var elapsed = DateTime.UtcNow - started;
            if (elapsed < itemDelay)
                await Task.Delay(itemDelay - elapsed, ct);
        }
    }

    // Pending и InProgress целей не осталось — задание можно закрывать: счётчики
    // пересчитываются точно и Completed ставится условным апдейтом (если пауза/отмена
    // успели раньше — ничего не трогаем).
    private async Task<bool> TryFinalize(MassActionJobDocument job, CancellationToken ct)
    {
        var inProgress = await massActionRepository.CountTargets(job.Id, MassActionTargetStatus.InProgress, ct);
        if (inProgress > 0)
            return false;

        var pending = await massActionRepository.CountTargets(job.Id, MassActionTargetStatus.Pending, ct);
        if (pending > 0)
            return false;

        var progress = await massActionRepository.RecountProgress(job.Id, job.Progress.Total, ct);

        if (await massActionRepository.TryCompleteJob(job.Id, progress, ct))
        {
            logger.LogInformation(
                "MassAction job completed JobId={JobId} Total={Total} Succeeded={Succeeded} Unchanged={Unchanged} Skipped={Skipped} Failed={Failed}",
                job.Id, progress.Total, progress.Succeeded, progress.Unchanged, progress.Skipped, progress.Failed);
        }

        return true;
    }

    private TimeSpan ComputeItemDelay(MassActionChangesDocument changes)
    {
        // Темп — по самой тяжёлой из затронутых частей
        var rate = rateDefault;

        if (changes.MarkRead)
            rate = Math.Min(rate, rateWithMarkRead);

        if (changes.Move != null)
            rate = Math.Min(rate, rateWithMove);

        if (rate <= 0)
            rate = 1;

        return TimeSpan.FromSeconds(1.0 / rate);
    }

    private async Task MaintenanceLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var reclaimed = await massActionRepository.ReclaimStuckTargets(claimTimeout, ct);
                if (reclaimed > 0)
                    logger.LogWarning("MassAction reclaim returned {Count} stuck target(s) to Pending", reclaimed);

                // Докат отмены после краша: статус Cancelled уже стоит, цели не удалены
                foreach (var job in await massActionRepository.GetCancelledUnpurgedJobs(ct))
                {
                    await massActionRepository.DeleteTargets(job.Id, ct);
                    await massActionRepository.MarkTargetsPurged(job.Id, ct);

                    logger.LogInformation("MassAction purge completed for cancelled job JobId={JobId}", job.Id);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in mass action maintenance loop");
            }

            try
            {
                await Task.Delay(maintenanceInterval, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
