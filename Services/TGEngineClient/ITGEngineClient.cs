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
}
