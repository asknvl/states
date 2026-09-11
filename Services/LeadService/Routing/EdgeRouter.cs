using states.Dtos.Edges;
using states.Mongo.Documents;

namespace states.Services.LeadService.Routing;

public class EdgeRouter(ILogger<EdgeRouter> logger) : IEdgeRouter
{
    private static readonly Random random = new();

    // Порядок выбора: сначала condition-грани по возрастанию Order (тай-брейк по Id),
    // первая совпавшая побеждает. Если ни одна не совпала, else-веткой работают обычные
    // грани той же ноды: Split (взвешенный ролл), затем Pass. AiRouter-грани сюда не
    // входят — их выбирает ИИ в ActionExecutor. null — лид не проходит никуда.
    public Task<Edge?> SelectEdge(FunnelLeadState leadState, IReadOnlyList<Edge> edges, CancellationToken ct)
    {
        if (edges.Count == 0)
            return Task.FromResult<Edge?>(null);

        // Один момент времени на весь выбор — все условия ноды видят одно и то же «сейчас».
        var nowUtc = DateTime.UtcNow;

        foreach (var edge in edges.OfType<ConditionEdge>().OrderBy(e => e.Order).ThenBy(e => e.Id))
        {
            if (ConditionEvaluator.Matches(edge.Condition, leadState, nowUtc, logger))
                return Task.FromResult<Edge?>(edge);
        }

        var fallback = SelectSplit(edges) ?? (Edge?)edges.OfType<PassEdge>().FirstOrDefault();
        return Task.FromResult(fallback);
    }

    private static Edge? SelectSplit(IReadOnlyList<Edge> edges)
    {
        var splits = edges.OfType<SplitEdge>().ToList();
        if (splits.Count == 0) return null;

        var totalPercentage = splits.Sum(e => e.Percentage);
        if (totalPercentage == 0) return null;

        var roll = random.Next(1, totalPercentage + 1);
        var cumulative = 0;

        foreach (var split in splits)
        {
            cumulative += split.Percentage;
            if (roll <= cumulative)
                return split;
        }

        return splits.Last();
    }

}
