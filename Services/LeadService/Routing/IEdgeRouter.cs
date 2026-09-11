using states.Dtos.Edges;
using states.Mongo.Documents;

namespace states.Services.LeadService.Routing;

public interface IEdgeRouter
{
    Task<Edge?> SelectEdge(FunnelLeadState leadState, IReadOnlyList<Edge> edges, CancellationToken ct);
}
