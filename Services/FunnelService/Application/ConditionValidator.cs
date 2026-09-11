using states.Dtos.Edges;
using states.Dtos.Edges.Conditions;
using states.Dtos.Funnels;
using static states.Exceptions.Funnels.FunnelExceptions;

namespace states.Services.FunnelService.Application
{
    /// <summary>
    /// Валидация condition-граней флоу при сохранении (AddFlow/UpdateFlow). Лимиты — как у
    /// фильтров чатов tgengine (ChatFilterTranslator). Невалидное дерево —
    /// FlowValidationException (контроллер отдаёт 400). Рантайм при этом всё равно
    /// защищается сам (см. ConditionEvaluator) — на случай документов, сохранённых в обход.
    /// </summary>
    public static class ConditionValidator
    {
        // Глубина считается по группам: and → or → and = 3. Условия глубину не добавляют.
        private const int maxGroupDepth = 3;
        private const int maxConditions = 30;
        private const int maxValuesPerCondition = 100;

        public static void Validate(Flow flow)
        {
            foreach (var edge in flow.Edges.OfType<ConditionEdge>())
            {
                if (edge.Condition is null)
                    throw new FlowValidationException($"Condition edge '{edge.Id}' has no condition.");

                var conditionCount = 0;
                Validate(edge.Condition, edge.Id, groupDepth: 0, ref conditionCount);
            }
        }

        private static void Validate(LeadCondition condition, Guid edgeId, int groupDepth, ref int conditionCount)
        {
            switch (condition)
            {
                case AndGroup group:
                    ValidateGroup(group.Children, edgeId, groupDepth + 1, ref conditionCount);
                    break;

                case OrGroup group:
                    ValidateGroup(group.Children, edgeId, groupDepth + 1, ref conditionCount);
                    break;

                default:
                    if (++conditionCount > maxConditions)
                        throw new FlowValidationException(
                            $"Condition edge '{edgeId}' has more than {maxConditions} conditions.");
                    ValidateCondition(condition, edgeId);
                    break;
            }
        }

        private static void ValidateGroup(
            IReadOnlyList<LeadCondition> children,
            Guid edgeId,
            int groupDepth,
            ref int conditionCount)
        {
            if (groupDepth > maxGroupDepth)
                throw new FlowValidationException(
                    $"Condition edge '{edgeId}': groups nested deeper than {maxGroupDepth}.");

            if (children is not { Count: > 0 })
                throw new FlowValidationException(
                    $"Condition edge '{edgeId}': group must contain at least one child.");

            foreach (var child in children)
            {
                if (child is null)
                    throw new FlowValidationException(
                        $"Condition edge '{edgeId}': group contains a null child.");

                Validate(child, edgeId, groupDepth, ref conditionCount);
            }
        }

        private static void ValidateCondition(LeadCondition condition, Guid edgeId)
        {
            switch (condition)
            {
                case TagsCondition tags:
                    RequireDefined(tags.Operator, edgeId, "tags");
                    RequireValues(tags.Values, edgeId, "tags");
                    break;

                case CampaignCondition campaign:
                    RequireDefined(campaign.Operator, edgeId, "campaign");
                    RequireValues(campaign.Values, edgeId, "campaign");
                    break;

                case DepositCountCondition depositCount:
                    RequireDefined(depositCount.Operator, edgeId, "depositCount");
                    if (depositCount.Value < 0)
                        throw new FlowValidationException(
                            $"Condition edge '{edgeId}': depositCount value must be non-negative.");
                    break;

                case TimeOfDayCondition timeOfDay:
                    // Окно нулевой длины бессмысленно: «круглосуточно» = не добавлять условие времени.
                    if (timeOfDay.From == timeOfDay.To)
                        throw new FlowValidationException(
                            $"Condition edge '{edgeId}': timeOfDay window is empty (from == to).");

                    if (string.IsNullOrWhiteSpace(timeOfDay.TimeZone) || !TimeZoneResolves(timeOfDay.TimeZone))
                        throw new FlowValidationException(
                            $"Condition edge '{edgeId}': unknown time zone '{timeOfDay.TimeZone}'.");

                    if (timeOfDay.Days is not null && timeOfDay.Days.Any(d => !Enum.IsDefined(d)))
                        throw new FlowValidationException(
                            $"Condition edge '{edgeId}': timeOfDay contains an invalid day of week.");
                    break;

                default:
                    throw new FlowValidationException(
                        $"Condition edge '{edgeId}': unknown condition type '{condition.GetType().Name}'.");
            }
        }

        // JsonStringEnumConverter пропускает и «сырые» числа — незнакомое значение enum'а
        // не должно доехать до базы.
        private static void RequireDefined<TEnum>(TEnum value, Guid edgeId, string conditionName)
            where TEnum : struct, Enum
        {
            if (!Enum.IsDefined(value))
                throw new FlowValidationException(
                    $"Condition edge '{edgeId}': unknown {conditionName} operator '{value}'.");
        }

        private static void RequireValues<T>(IReadOnlyCollection<T>? values, Guid edgeId, string conditionName)
        {
            if (values is not { Count: > 0 })
                throw new FlowValidationException(
                    $"Condition edge '{edgeId}': {conditionName} condition must contain at least one value.");

            if (values.Count > maxValuesPerCondition)
                throw new FlowValidationException(
                    $"Condition edge '{edgeId}': {conditionName} condition has more than {maxValuesPerCondition} values.");
        }

        private static bool TimeZoneResolves(string timeZone)
        {
            try
            {
                TimeZoneInfo.FindSystemTimeZoneById(timeZone);
                return true;
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return false;
            }
        }
    }
}
