using states.Services.FunnelService.Application;
using System.Text.Json.Serialization;

namespace states.Dtos.Edges.Conditions
{
    /// <summary>
    /// Узел дерева условий condition-грани: группа (and/or) или типизированное условие по
    /// данным лида. Дискриминатор — поле "type" в JSON. Семантика повторяет фильтры чатов
    /// tgengine (ChatFilterExpression), но вычисляется in-memory по снапшоту FunnelLeadState
    /// в момент перехода (см. ConditionEvaluator). Глубина и число условий ограничены
    /// валидатором (ConditionValidator).
    /// </summary>
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(AndGroup), "and")]
    [JsonDerivedType(typeof(OrGroup), "or")]
    [JsonDerivedType(typeof(TagsCondition), "tags")]
    [JsonDerivedType(typeof(CampaignCondition), "campaign")]
    [JsonDerivedType(typeof(DepositCountCondition), "depositCount")]
    [JsonDerivedType(typeof(TimeOfDayCondition), "timeOfDay")]
    public abstract record LeadCondition;

    #region groups

    /// <summary>Все дочерние условия истинны.</summary>
    public sealed record AndGroup(IReadOnlyList<LeadCondition> Children) : LeadCondition;

    /// <summary>Хотя бы одно дочернее условие истинно.</summary>
    public sealed record OrGroup(IReadOnlyList<LeadCondition> Children) : LeadCondition;

    #endregion

    #region conditions

    /// <summary>Теги лида (FunnelLeadState.Tags). Значения — id тегов тенанта.</summary>
    public sealed record TagsCondition(
        TagsFilterOperator Operator,
        IReadOnlyCollection<Guid> Values
    ) : LeadCondition;

    /// <summary>Кампания лида (FunnelLeadState.CampaignId).</summary>
    public sealed record CampaignCondition(
        SetFilterOperator Operator,
        IReadOnlyCollection<Guid> Values
    ) : LeadCondition;

    /// <summary>Число принятых депозитов лида (FunnelLeadState.DepositCount).</summary>
    public sealed record DepositCountCondition(
        NumberFilterOperator Operator,
        int Value
    ) : LeadCondition;

    /// <summary>
    /// Текущее время суток в заданной таймзоне (IANA-id, напр. "Europe/Moscow").
    /// Полуинтервал [From, To): смежные окна 09:00–18:00 и 18:00–09:00 разбивают сутки без
    /// дыр и двойных попаданий на границе. From &gt; To — окно через полночь. День недели
    /// проверяется по текущему моменту в той же зоне: для ночного окна понедельника
    /// 22:00–06:00 вторник 01:00 — это уже Tuesday.
    /// </summary>
    public sealed record TimeOfDayCondition(
        TimeOnly From,
        TimeOnly To,
        string TimeZone,
        IReadOnlyCollection<DayOfWeek>? Days = null
    ) : LeadCondition;

    #endregion
}
