using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using states.Services.FunnelService.Application;

namespace states.Mongo.Documents.Edges.Conditions
{
    /// <summary>
    /// BSON-зеркало дерева условий condition-грани (states.Dtos.Edges.Conditions.LeadCondition).
    /// Дискриминаторы совпадают с JSON-дискриминаторами DTO, enum'ы хранятся строками.
    /// </summary>
    [BsonDiscriminator("condition")]
    [BsonKnownTypes(
        typeof(AndGroupDocument),
        typeof(OrGroupDocument),
        typeof(TagsConditionDocument),
        typeof(CampaignConditionDocument),
        typeof(DepositCountConditionDocument),
        typeof(TimeOfDayConditionDocument))]
    public abstract record LeadConditionDocument;

    [BsonDiscriminator("and")]
    public sealed record AndGroupDocument : LeadConditionDocument
    {
        [BsonElement("children")]
        public List<LeadConditionDocument> Children { get; init; } = [];
    }

    [BsonDiscriminator("or")]
    public sealed record OrGroupDocument : LeadConditionDocument
    {
        [BsonElement("children")]
        public List<LeadConditionDocument> Children { get; init; } = [];
    }

    [BsonDiscriminator("tags")]
    public sealed record TagsConditionDocument : LeadConditionDocument
    {
        [BsonElement("operator")]
        [BsonRepresentation(BsonType.String)]
        public TagsFilterOperator Operator { get; init; }

        [BsonElement("values")]
        public List<Guid> Values { get; init; } = [];
    }

    [BsonDiscriminator("campaign")]
    public sealed record CampaignConditionDocument : LeadConditionDocument
    {
        [BsonElement("operator")]
        [BsonRepresentation(BsonType.String)]
        public SetFilterOperator Operator { get; init; }

        [BsonElement("values")]
        public List<Guid> Values { get; init; } = [];
    }

    [BsonDiscriminator("depositCount")]
    public sealed record DepositCountConditionDocument : LeadConditionDocument
    {
        [BsonElement("operator")]
        [BsonRepresentation(BsonType.String)]
        public NumberFilterOperator Operator { get; init; }

        [BsonElement("value")]
        public int Value { get; init; }
    }

    [BsonDiscriminator("timeOfDay")]
    public sealed record TimeOfDayConditionDocument : LeadConditionDocument
    {
        // Время суток храним строкой "HH:mm" — человекочитаемо в базе и не зависит
        // от TimeOnly-сериализатора драйвера.
        [BsonElement("from")]
        public string From { get; init; } = default!;

        [BsonElement("to")]
        public string To { get; init; } = default!;

        [BsonElement("timeZone")]
        public string TimeZone { get; init; } = default!;

        [BsonElement("days")]
        [BsonRepresentation(BsonType.String)]
        public List<DayOfWeek>? Days { get; init; }
    }
}
