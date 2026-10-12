using System.Text.Json;
using System.Text.Json.Serialization;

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

/// <summary>
/// Срез GET /chats/{chatId} tgengine (лишние поля ответа игнорируются): идентичность чата
/// для заведения лида чату без lead state (bindCampaign). GlobalId юзера — тот же, что в
/// событиях подписки, по нему campaigns ведёт своих лидов.
/// </summary>
public sealed record ChatInfoDto(
    Guid Id,
    Guid TenantId,
    Guid SpaceId,
    Guid BotId,
    ChatUserInfoDto User);

public sealed record ChatUserInfoDto(
    Guid GlobalId,

    // Id юзера во внешнем мессенджере (у tgengine в ответе — telegramId): становится
    // ExternalId создаваемого лида, его читает макрос {externalId} в текстах и вебхуках
    [property: JsonPropertyName("telegramId")] long ExternalId);
