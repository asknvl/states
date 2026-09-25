using states.Dtos.Edges.Conditions;
using states.Mongo.Documents;
using states.Services.FunnelService.Application;

namespace states.Services.LeadService.Routing;

/// <summary>
/// Вычисляет дерево условий condition-грани по снапшоту лида. Чистая функция без I/O:
/// все поля условий уже денормализованы на FunnelLeadState, а «сейчас» передаётся снаружи,
/// чтобы все грани одной ноды видели один и тот же момент. Битое условие (неизвестный тип,
/// нерезолвящаяся таймзона) не роняет роутинг — трактуется как несовпавшее с записью в лог.
/// </summary>
public static class ConditionEvaluator
{
    public static bool Matches(LeadCondition? condition, FunnelLeadState leadState, DateTime nowUtc, ILogger logger)
    {
        // Грань без условия (легаси-документы, сохранённые до валидатора) — несовпавшая:
        // лид уходит в else-ветку, как и при любом другом битом условии.
        if (condition is null)
        {
            logger.LogWarning("Condition edge has no condition, treated as non-matching");
            return false;
        }

        switch (condition)
        {
            case AndGroup group:
                return group.Children.All(c => Matches(c, leadState, nowUtc, logger));

            case OrGroup group:
                return group.Children.Any(c => Matches(c, leadState, nowUtc, logger));

            case TagsCondition tags:
                return MatchesTags(tags, leadState);

            case CampaignCondition campaign:
                return MatchesCampaign(campaign, leadState);

            case DepositCountCondition depositCount:
                return CompareNumbers(leadState.DepositCount, depositCount.Operator, depositCount.Value);

            case TimeOfDayCondition timeOfDay:
                return MatchesTimeOfDay(timeOfDay, nowUtc, logger);

            default:
                logger.LogError(
                    "Unknown condition type {ConditionType}, treated as non-matching",
                    condition.GetType().Name);
                return false;
        }
    }

    private static bool MatchesTags(TagsCondition condition, FunnelLeadState leadState)
    {
        var leadTags = leadState.Tags.Select(t => t.Id).ToHashSet();

        return condition.Operator switch
        {
            TagsFilterOperator.HasAnyOf => condition.Values.Any(leadTags.Contains),
            TagsFilterOperator.HasAllOf => condition.Values.All(leadTags.Contains),
            TagsFilterOperator.HasNoneOf => !condition.Values.Any(leadTags.Contains),
            TagsFilterOperator.HasOnly => leadTags.Count > 0 && leadTags.IsSubsetOf(condition.Values),
            _ => false
        };
    }

    private static bool MatchesCampaign(CampaignCondition condition, FunnelLeadState leadState)
    {
        return condition.Operator switch
        {
            SetFilterOperator.IsAnyOf =>
                leadState.CampaignId is not null && condition.Values.Contains(leadState.CampaignId.Value),

            // Лид без кампании подходит под IsNoneOf: его значение точно не из набора
            // (та же семантика, что в фильтрах чатов tgengine).
            SetFilterOperator.IsNoneOf =>
                leadState.CampaignId is null || !condition.Values.Contains(leadState.CampaignId.Value),

            _ => false
        };
    }

    private static bool CompareNumbers<T>(T actual, NumberFilterOperator op, T expected)
        where T : IComparable<T>
    {
        var comparison = actual.CompareTo(expected);

        return op switch
        {
            NumberFilterOperator.Equals => comparison == 0,
            NumberFilterOperator.GreaterThan => comparison > 0,
            NumberFilterOperator.GreaterThanOrEquals => comparison >= 0,
            NumberFilterOperator.LessThan => comparison < 0,
            NumberFilterOperator.LessThanOrEquals => comparison <= 0,
            _ => false
        };
    }

    private static bool MatchesTimeOfDay(TimeOfDayCondition condition, DateTime nowUtc, ILogger logger)
    {
        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(condition.TimeZone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Валидация не пускает нерезолвящиеся зоны при сохранении флоу; сюда можно попасть
            // только при рассинхроне tz-данных хоста — деградируем до UTC, а не роняем переход.
            logger.LogWarning("Time zone '{TimeZone}' not found, falling back to UTC", condition.TimeZone);
            timeZone = TimeZoneInfo.Utc;
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timeZone);

        if (condition.Days is { Count: > 0 } && !condition.Days.Contains(local.DayOfWeek))
            return false;

        var time = TimeOnly.FromDateTime(local);

        // Полуинтервал [From, To); From > To — окно через полночь ("22:00"–"06:00").
        return condition.From <= condition.To
            ? time >= condition.From && time < condition.To
            : time >= condition.From || time < condition.To;
    }
}
