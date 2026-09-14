namespace states.Dtos.Funnels
{
    /// <summary>Имена сущностей по id. Ненайденные id в словари не попадают.</summary>
    public sealed record LookupResponseDto(
        Dictionary<Guid, string> Funnels,
        Dictionary<Guid, string> Flows,
        Dictionary<Guid, string> Nodes,
        Dictionary<Guid, string> Tags);
}
