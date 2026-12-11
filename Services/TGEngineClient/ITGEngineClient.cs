using states.Services.TGEngineClient.Dtos;

namespace states.Services.TgEngineService;

public interface ITGEngineClient
{
    Task SendPreset(
        Guid tenantId,
        Guid spaceId,
        Guid botId,
        Guid chatId,
        List<Variable> variables,
        Guid funnelId,
        Guid presetId,
        bool needPin,
        CancellationToken ct);

    Task SendAiTextMessages(
        Guid tenantId,
        Guid spaceId,
        Guid botId,
        Guid chatId,
        List<Variable> variables,
        string text,
        CancellationToken ct);

    Task SendTyping(
        Guid tenantId,
        Guid spaceId,
        Guid botId,
        Guid chatId,
        int durationMs,
        CancellationToken ct);

    Task ReadChatHistory(
        Guid tenantId,
        Guid spaceId,
        Guid botId,
        Guid chatId,
        CancellationToken ct);

    /// <summary>
    /// Ручная блокировка лида оператором: юзербот блокирует пира в Telegram, обычный бот
    /// только взводит has_output_block (tgengine игнорирует входящие такого чата).
    /// Вызывается ДО смены статуса лида на Blocked — ошибка здесь значит, что блокировка
    /// не применилась и статус менять нельзя.
    /// </summary>
    Task BlockPeer(
        Guid tenantId,
        Guid spaceId,
        Guid botId,
        Guid chatId,
        CancellationToken ct);

    /// <summary>
    /// Снятие ручной блокировки (симметрично BlockPeer) — ДО возврата лиду другого статуса.
    /// </summary>
    Task UnblockPeer(
        Guid tenantId,
        Guid spaceId,
        Guid botId,
        Guid chatId,
        CancellationToken ct);

    Task<List<ChatContextMessageDto>> GetContextMessages(
        Guid tenantId,
        Guid botId,
        Guid chatId,
        int lastMessagesNumber,
        bool returnFromLastOutcoming,
        bool isImageDetailed,
        CancellationToken ct);

    Task<List<PresetRefDto>> GetFunnelPresetRefs(
        Guid tenantId,
        Guid funnelId,
        CancellationToken ct);

    Task<ClonePresetsResultDto> ClonePresets(
        Guid tenantId,
        Guid targetSpaceId,
        Guid targetFunnelId,
        IReadOnlyList<ClonePresetItemDto> items,
        CancellationToken ct);

    /// <summary>
    /// Клон пресетов в другой тенант с физическим копированием медиа (новые объекты S3):
    /// копия не делит с источником ни документов, ни файлов.
    /// authorId/authorName проставляются всем клонам как есть (null — без автора).
    /// </summary>
    Task<ClonePresetsCrossTenantResultDto> ClonePresetsCrossTenant(
        Guid sourceTenantId,
        Guid targetTenantId,
        Guid targetSpaceId,
        Guid targetFunnelId,
        IReadOnlyList<ClonePresetItemDto> items,
        Guid? authorId,
        string? authorName,
        CancellationToken ct);

    Task<DeletePresetsByFolderResultDto> DeletePresetsByFolder(
        Guid tenantId,
        Guid funnelId,
        Guid folderId,
        CancellationToken ct);

    /// <summary>
    /// Резолв выборки чатов в полный список chatId (аудитория масс-действия).
    /// 400 от tgengine (кривой фильтр, выборка больше потолка) приходит как
    /// TgEngineRejectedException и уезжает клиенту тем же 400.
    /// </summary>
    Task<ResolveChatIdsResponseDto> ResolveChatIds(
        ResolveChatIdsRequestDto request,
        CancellationToken ct);

    /// <summary>
    /// Идентичность чата (бот/спейс/глобальный и внешний id юзера) — bindCampaign заводит
    /// по ней лида чату без lead state. null — чат не найден (удалён между резолвом и
    /// исполнением).
    /// </summary>
    Task<ChatInfoDto?> GetChatInfo(Guid chatId, CancellationToken ct);

    /// <summary>
    /// Удаляет чат в tgengine (чат, сообщения, подписки). Чата уже нет — не ошибка: удаление
    /// лида можно повторять.
    /// </summary>
    Task DeleteChat(Guid tenantId, Guid chatId, CancellationToken ct);
}
