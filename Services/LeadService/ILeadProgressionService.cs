using states.Dtos.Leads;
using states.Mongo.Documents;

namespace states.Services.LeadService;

public interface ILeadProgressionService
{    
    Task EnterFunnel(EnterFunnelRequest request, CancellationToken ct);
    Task TransitionToNextNode(Guid leadStateId, CancellationToken ct);
    Task CompleteNodeActions(Guid leadStateId, Guid nodeId, CancellationToken ct);
    Task ClearLeadStateByChat(Guid tenantId, Guid chatId);

    // Полное удаление лида по leadId: лид в campaigns, его чаты в tgengine, затем все его
    // состояния, их задачи и события лида. Повторный вызов после сбоя безопасен.
    // KeyNotFoundException — лида нет.
    Task DeleteLead(Guid tenantId, string leadId, CancellationToken ct);
    Task HandleIncomingSignal(Guid tenantId, Guid botId, Guid chatId, CancellationToken ct);
    Task SetLeadFunnelPosition(Guid tenantId, string leadId, Guid funnelId, Guid flowId, Guid nodeId, CancellationToken ct);

    // Перенос конкретного состояния лида — когда состояний несколько и вызывающий знает, какое двигать.
    Task SetLeadFunnelPosition(FunnelLeadState leadState, Guid funnelId, Guid flowId, Guid nodeId, CancellationToken ct);
    Task SetLeadStatus(Guid tenantId, Guid chatId, LeadFunnelStatus status, CancellationToken ct);
    // Возвращает реально заблокированные lead states — по ним пишутся лид-события
    // деактивации; повторный вызов по уже заблокированному чату вернёт пустой список.
    Task<List<FunnelLeadState>> MarkLeadBlocked(Guid tenantId, Guid chatId, CancellationToken ct);
    Task ExecuteTransitionByEdge(Guid leadStateId, Guid edgeId, CancellationToken ct);
    Task UpdateLeadStateByChatId(Guid tenantId, Guid spaceId, Guid botId, Guid chatId, SetLeadStateRequest dto, CancellationToken ct);

    // Ручная установка статуса по id стейта: Manual/Error дополнительно отменяют всю
    // ожидающую автоматику лида (экшены, пуши, отложенную прочитку). Общий путь для
    // PATCH-ручки и масс-действий.
    Task SetLeadStateStatus(Guid leadStateId, LeadFunnelStatus status, CancellationToken ct);

    // Разовый бэкфилл: переотправляет депозитные события по всем лидам с депозитами, чтобы
    // заполнить lead_deposits в tgengine. Идемпотентно (upsert last-write-wins). Возвращает
    // число обработанных лидов.
    Task<int> BackfillDeposits(CancellationToken ct);
}
