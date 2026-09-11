using MongoDB.Bson.Serialization.Attributes;
using states.Mongo.Documents.Edges.Conditions;
using states.Services.FunnelService.Application;

namespace states.Mongo.Documents.Edges
{
    [BsonDiscriminator(nameof(EdgeType.Condition))]
    public sealed record ConditionEdgeDocument : EdgeDocument
    {
        [BsonElement("order")]
        public int Order { get; init; }

        [BsonElement("condition")]
        public LeadConditionDocument Condition { get; init; } = default!;

        [BsonElement("label")]
        public string? Label { get; init; }
    }
}
