using states.Dtos.Edges.Conditions;

namespace states.Dtos.Edges
{
    /// <summary>
    /// Грань с условием по данным лида: лид проходит по ней, только если дерево Condition
    /// истинно в момент перехода. Condition-грани одной ноды проверяются по возрастанию
    /// Order (при равенстве — по Id), первая совпавшая побеждает; если ни одна не совпала,
    /// else-веткой работают обычные Pass/Split-грани той же ноды (см. EdgeRouter).
    /// Label — короткое имя ветки для канвы («VIP», «Ночь»); null — UI рисует своё.
    /// Condition = null встречается только в легаси-документах, сохранённых в обход
    /// валидатора: рантайм такую грань считает несовпавшей, а сохранение флоу с ней
    /// ConditionValidator не пропустит, пока условие не заполнят.
    /// </summary>
    public sealed record ConditionEdge(
        Guid Id,
        Guid Source,
        Guid Target,
        int Order,
        LeadCondition? Condition,
        string? Label = null
    ) : Edge(
        Id: Id,
        Source: Source,
        Target: Target
    );
}
