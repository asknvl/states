using states.Mongo.Documents;
using states.Mongo.Repositories;

namespace states.Services.LeadService.Worker;

public sealed class PushWorkerService : BackgroundService
{
    // Фолбек, если PushWorker:MaxOverdueHours не задан в конфиге: просрочка больше часа
    // гасит пуш. Короткие опоздания (рестарт/деплой, минуты) порог переживают.
    private const double DefaultMaxOverdueHours = 1;

    private readonly IPushTaskRepository taskRepository;
    private readonly ILeadStateRepository leadStateRepository;
    private readonly IPushExecutor pushExecutor;
    private readonly ILogger<PushWorkerService> logger;

    private readonly TimeSpan pollingInterval = TimeSpan.FromSeconds(1);
    private readonly int maxConcurrency = 10;

    // Максимально допустимая просрочка отправки: пуш, опоздавший сильнее, гасится вместо
    // отправки — единое правило для всех причин опоздания (лид был заблокирован, лид вернулся
    // в ноду позже расписания пушей, сервис лежал). Свежие и слегка опоздавшие уходят как обычно.
    private readonly TimeSpan maxOverdue;

    public PushWorkerService(
        IPushTaskRepository taskRepository,
        ILeadStateRepository leadStateRepository,
        IPushExecutor pushExecutor,
        IConfiguration configuration,
        ILogger<PushWorkerService> logger)
    {
        this.taskRepository = taskRepository;
        this.leadStateRepository = leadStateRepository;
        this.pushExecutor = pushExecutor;
        this.logger = logger;

        maxOverdue = TimeSpan.FromHours(
            configuration.GetValue("PushWorker:MaxOverdueHours", DefaultMaxOverdueHours));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("PushWorkerService started");

        var semaphore = new SemaphoreSlim(maxConcurrency);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await semaphore.WaitAsync(stoppingToken);

                var task = await taskRepository.ClaimNext(stoppingToken);
                if (task is null)
                {
                    semaphore.Release();
                    await Task.Delay(pollingInterval, stoppingToken);
                    continue;
                }

                _ = ProcessTask(task, semaphore, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error claiming push task");
                semaphore.Release();
                await Task.Delay(pollingInterval, stoppingToken);
            }
        }

        logger.LogInformation("PushWorkerService stopped");
    }

    private async Task ProcessTask(PushTaskDocument task, SemaphoreSlim semaphore, CancellationToken ct)
    {
        try
        {
            logger.LogInformation($"PushWorkerService Processing Task: {task.Id}");

            // Manual (лида ведёт оператор), Error (лид выпал из автоматики по ошибке) и Blocked
            // (писать некуда) глушат пуши: сюда попадают таски, забранные в работу до перевода
            // статуса — pending-таски отменяет CancelPendingTasks при самом переводе. Fail здесь —
            // не «ошибка»: у push-тасок нет терминальных статусов, Fail и Complete одинаково просто
            // удаляют документ (память об отправленных пушах живёт в FunnelLeadState.Pushes),
            // так что это обычная отмена.
            var leadStatus = await leadStateRepository.GetStatus(task.LeadStateId, ct);
            if (leadStatus is null or LeadFunnelStatus.Manual or LeadFunnelStatus.Error or LeadFunnelStatus.Blocked)
            {
                logger.LogInformation(
                    "Push task {TaskId} dropped: lead {LeadStateId} status is {Status}",
                    task.Id, task.LeadStateId, leadStatus?.ToString() ?? "deleted");

                await taskRepository.Fail(task.Id, ct);
                return;
            }

            // Inactivity-пуш (AiReply-нода) отправляем, только если лид молчал весь свой delay.
            // Якорь таска = ScheduledAt - Delay; если лид писал после якоря — переносим отправку
            // на LastIncomingAt + Delay. Проверка в момент отправки самовосстанавливающаяся:
            // сколько бы сообщений ни пришло, таск просто едет вперёд, пока delay тишины не выдержан.
            if (task.IsInactivityPush)
            {
                var delay = task.Delay ?? TimeSpan.Zero;
                var leadState = await leadStateRepository.GetLeadState(task.LeadStateId, ct);

                if (leadState.LastIncomingAt is { } lastIncoming && lastIncoming > task.ScheduledAt - delay)
                {
                    var newScheduledAt = lastIncoming + delay;

                    await taskRepository.Reschedule(task.Id, newScheduledAt, ct);

                    logger.LogInformation(
                        "Push task {TaskId} rescheduled to {NewScheduledAt} for lead {LeadStateId} — lead wrote at {LastIncomingAt}",
                        task.Id, newScheduledAt, task.LeadStateId, lastIncoming);
                    return;
                }
            }

            // Протухший пуш не навёрстываем: его окно прошло, пока лид был заблокирован /
            // нода была пройдена давно / сервис лежал. Обязательно будим следующего в цепочке —
            // UnlockNext триггерится только обработкой предыдущего, без него хвост навсегда
            // завис бы в Waiting (в отличие от Fail-ов выше, где хвост отменяет
            // CancelPendingTasks при смене статуса лида). Следующий, если тоже протух, погаснет
            // тем же путём; свежие уйдут по расписанию. В FunnelLeadState.Pushes погашенный
            // не попадает — «отправленным» он не считается.
            var overdue = DateTime.UtcNow - task.ScheduledAt;
            if (overdue > maxOverdue)
            {
                logger.LogInformation(
                    "Push task {TaskId} dropped as overdue for lead {LeadStateId}: scheduledAt={ScheduledAt}, overdue={Overdue}",
                    task.Id, task.LeadStateId, task.ScheduledAt, overdue);

                await taskRepository.Fail(task.Id, ct);
                await taskRepository.UnlockNext(task.LeadStateId, task.NodeId, task.Order, ct);
                return;
            }

            await pushExecutor.Execute(task, ct);
            await leadStateRepository.MarkPushCompleted(task.LeadStateId, task.PushId, ct);
            await taskRepository.Complete(task.Id, ct);
            await taskRepository.UnlockNext(task.LeadStateId, task.NodeId, task.Order, ct);

            logger.LogInformation("Push task {TaskId} completed for lead {LeadStateId}",
                task.Id, task.LeadStateId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // shutting down
        }
        // Лид недостижим (заблокировал бота или удалил аккаунт) — ожидаемый конец диалога,
        // а не сбой: писать ему некуда, чинить нечего. Статус Blocked приедет событием
        // деактивации бота из tgengine.
        catch (TelegramActionException ex) when (ex.IsUserUnreachable)
        {
            logger.LogWarning(ex,
                "Push task {TaskId} stopped: lead {LeadStateId} is unreachable ({Code})",
                task.Id, task.LeadStateId, ex.Code);

            await taskRepository.Fail(task.Id, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Push task {TaskId} failed", task.Id);
            await taskRepository.Fail(task.Id, ct);
        }
        finally
        {
            semaphore.Release();
        }
    }
}
