using System.Text.Json.Serialization;
using states.Services.CampaignService;
using states.Services.LeadService;

namespace states.Dtos.MassActions;

/// <summary>
/// Что сделать с каждым лидом выборки — любая комбинация частей, минимум одна.
/// Порядок применения: move → status → теги → markRead; явный статус перекрывает
/// статус, который дала нода (семантика PATCH .../chats/{chatId}/state).
/// </summary>
public sealed class MassActionChangesDto
{
    /// <summary>Движение по воронке — не более одного варианта.</summary>
    public MassActionMove? Move { get; set; }

    /// <summary>Разрешены Manual, Finished, Waiting и Nothing (вернуть лида в автоматику — типовой кейс: снять Error).</summary>
    public LeadFunnelStatus? Status { get; set; }

    public List<Guid>? RemoveTagIds { get; set; }

    /// <summary>
    /// Только id: имена сервер резолвит из словаря тенантных тегов при создании задания,
    /// несуществующий id — 400. Новые теги масс-действием не создаются.
    /// </summary>
    public List<Guid>? AddTagIds { get; set; }

    /// <summary>Пометить входящие сообщения чата прочитанными.</summary>
    public bool MarkRead { get; set; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SetPositionMove), "setPosition")]
[JsonDerivedType(typeof(RepeatCurrentNodeMove), "repeatCurrentNode")]
[JsonDerivedType(typeof(NextNodeMove), "nextNode")]
[JsonDerivedType(typeof(BindCampaignMove), "bindCampaign")]
public abstract record MassActionMove;

/// <summary>Поставить лида на конкретную ноду. Лид уже на ней — Unchanged (без перезапуска действий).</summary>
public sealed record SetPositionMove(
    Guid FunnelId,
    Guid FlowId,
    Guid NodeId) : MassActionMove;

/// <summary>Повторить текущий степ: повторный вход в текущую ноду — её действия и пуши выполняются ещё раз.</summary>
public sealed record RepeatCurrentNodeMove : MassActionMove;

/// <summary>Перейти на следующую ноду по исходящим граням текущей.</summary>
public sealed record NextNodeMove : MassActionMove;

/// <summary>
/// Привязать лида к кампании и запустить по её флоу. Flow (Paid | Organic) выбирает
/// оператор. Лид, уже привязанный к какой-либо кампании, пропускается (Skipped) —
/// перепривязки нет. Лид регистрируется и в campaigns (подписки/статистика); чату
/// вовсе без лида (трафик до настройки кампании) лид создаётся с нуля — leadId выдаёт
/// campaigns, вход обычным EnterFunnel.
/// </summary>
public sealed record BindCampaignMove(
    Guid CampaignId,
    CampaignBindTrafficType Flow) : MassActionMove;
