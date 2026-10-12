namespace states.Services.TGEngineClient.Dtos
{
    // Тело запроса POST /actions/block и /actions/unblock в tgengine (SetPeerBlockAction).
    // Вызывается при ручной блокировке/разблокировке лида оператором ДО смены статуса:
    // юзербот блокирует/разблокирует пира в Telegram, обычный бот только ставит/снимает
    // флаг has_output_block, по которому tgengine игнорирует входящие.
    internal record SetPeerBlockDto(
       Guid TenantId,
       Guid SpaceId,
       Guid BotId,
       Guid ChatId);
}
