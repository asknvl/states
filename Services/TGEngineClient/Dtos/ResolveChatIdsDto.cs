using System.Text.Json;

namespace states.Services.TGEngineClient.Dtos;

/// <summary>
/// Запрос tgengine POST /chats/v2/resolve-ids: выборка чатов → полный список chatId.
/// Фильтры states не парсит — opaque JSON как пришёл от UI (контракт тот же, что у
/// defaultFilter/smartFilter масс-пуша, валидирует их tgengine).
/// </summary>
public sealed record ResolveChatIdsRequestDto(
    Guid TenantId,
    IReadOnlyCollection<Guid>? SpaceIds,
    IReadOnlyCollection<Guid>? BotIds,
    JsonElement? DefaultFilter,
    JsonElement? SmartFilter);

/// <summary>Ответ резолва: все chatId выборки без пагинации (потолок — на стороне tgengine, сверх него 400).</summary>
public sealed record ResolveChatIdsResponseDto(
    int Total,
    List<Guid> ChatIds);
