using System.Text.Json;

namespace states.Services.TGEngineClient.Dtos;

/// <summary>
/// Запрос tgengine POST /chats/v2/resolve-ids: выборка чатов → полный список chatId.
/// Контракт аудитории масс-пуша: selectAll=true — фильтр минус excludeChatIds,
/// selectAll=false — только includeChatIds (tgengine отсеивает id вне скоупа).
/// Фильтры states не парсит — opaque JSON как пришёл от UI, валидирует их tgengine.
/// </summary>
public sealed record ResolveChatIdsRequestDto(
    Guid TenantId,
    IReadOnlyCollection<Guid>? SpaceIds,
    IReadOnlyCollection<Guid>? BotIds,
    bool SelectAll,
    IReadOnlyCollection<Guid>? IncludeChatIds,
    IReadOnlyCollection<Guid>? ExcludeChatIds,
    JsonElement? DefaultFilter,
    JsonElement? SmartFilter);

/// <summary>Ответ резолва: все chatId выборки без пагинации (потолок — на стороне tgengine, сверх него 400).</summary>
public sealed record ResolveChatIdsResponseDto(
    int Total,
    List<Guid> ChatIds);
