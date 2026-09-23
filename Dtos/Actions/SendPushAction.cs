using states.Services.FunnelService.Application;

namespace states.Dtos.Actions
{
    /// <summary>
    /// SourcePresetId — маркер вставки из буфера, см. <see cref="SendPresetAction"/>.
    /// </summary>
    public sealed record SendPushAction(
        Guid Id,
        TimeSpan? Delay,
        Guid PresetId,
        Guid? SourcePresetId = null
    ) : NodeAction(
        Id: Id,
        Delay: Delay
    );
}
