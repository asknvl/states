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

        // null — легаси-документы без условия (сохранены до/в обход валидатора);
        // читающий код обязан это переживать, а не ронять всю воронку.
        [BsonElement("condition")]
        public LeadConditionDocument? Condition { get; init; }

        [BsonElement("label")]
        public string? Label { get; init; }
    }
}
