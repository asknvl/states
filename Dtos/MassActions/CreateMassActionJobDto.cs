using System.Text.Json;

namespace states.Dtos.MassActions;

/// <summary>
/// Создание массового действия: выборка чатов (фильтры ui, скоуп spaceId+botIds) резолвится
/// синхронным вызовом tgengine /chats/v2/resolve-ids, цели снапшотятся на момент создания.
/// </summary>
public sealed class CreateMassActionJobDto
{
    public Guid TenantId { get; set; }

    /// <summary>Спейс задания: выборка целей скоупится им, задание видно в его скоупе.</summary>
    public Guid SpaceId { get; set; }

    /// <summary>Боты выборки внутри спейса; пусто — все боты спейса.</summary>
    public List<Guid>? BotIds { get; set; }

    public string Name { get; set; } = default!;

    public Guid? AuthorId { get; set; }
    public string? AuthorName { get; set; }

    public MassActionChangesDto Changes { get; set; } = default!;

    /// <summary>
    /// Контракт аудитории масс-пуша: true (дефолт) — все по фильтру минус ExcludeChatIds;
    /// false — только явный IncludeChatIds (юзер отметил чаты руками, фильтры игнорируются).
    /// </summary>
    public bool SelectAll { get; set; } = true;

    /// <summary>
    /// Явный список чатов при SelectAll=false. tgengine прогоняет его через скоуп
    /// (спейс + боты задания): чужие и несуществующие id молча отсеиваются.
    /// </summary>
    public List<Guid>? IncludeChatIds { get; set; }

    /// <summary>Исключения при SelectAll=true (юзер снял галочки в превью выборки).</summary>
    public List<Guid>? ExcludeChatIds { get; set; }

    /// <summary>
    /// Плоский фильтр выборки (контракт defaultFilter масс-пуша). states не парсит —
    /// прозрачно уходит в tgengine. Взаимоисключающе со SmartFilter; оба null — весь скоуп.
    /// </summary>
    public JsonElement? DefaultFilter { get; set; }

    /// <summary>Смарт-фильтр (дерево and/or, контракт filter из /chats/v2/search). Взаимоисключающе с DefaultFilter.</summary>
    public JsonElement? SmartFilter { get; set; }

    /// <summary>
    /// Ключ идемпотентности — генерит клиент (GUID на нажатие «Запустить») и переиспользует
    /// при ретраях того же запроса; повтор с тем же ключом возвращает уже созданное задание.
    /// </summary>
    public string? IdempotencyKey { get; set; }
}
