using states.Services.FunnelService.Application;

namespace states.Dtos.Actions
{
    /// <summary>
    /// SourcePresetId — маркер вставки из буфера: PresetId сгенерирован фронтом и пресета
    /// с таким id ещё нет, клон источника материализуется при сохранении флоу. В Mongo
    /// поле не сохраняется и в ответах сервера всегда null.
    /// </summary>
    public sealed record SendPresetAction(
        Guid Id,
        TimeSpan? Delay,
        Guid PresetId,
        bool NeedPin,
        Guid? SourcePresetId = null
    ) : NodeAction(
        Id: Id,
        Delay: Delay
    );
}
