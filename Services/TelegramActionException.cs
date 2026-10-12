namespace states.Services;

// Telegram отказался выполнить операцию (FLOOD_WAIT, USER_IS_BLOCKED, PEER_ID_INVALID и т.п.).
// tgengine отдаёт такие отказы как 422 с кодом в теле. В отличие от TransientActionException
// ретраить бессмысленно — повтор упрётся в тот же лимит или ту же блокировку, поэтому
// ActionWorkerService валит таску сразу и уводит лида в Error.
public class TelegramActionException : Exception
{
    // Лид недостижим: заблокировал бота, удалил аккаунт либо заблокирован нами самими
    // (YOU_BLOCKED_USER — юзербот после ручной блокировки оператором: гонка между блокировкой
    // и уже забранной воркером таской). Особый случай: в Error не уводим — писать некуда,
    // а в Blocked лида переведёт событие деактивации бота из tgengine (см. GlobalEventProcessor)
    // либо он уже Blocked руками оператора.
    public static bool IsUserUnreachableCode(string? code) =>
        code is "USER_IS_BLOCKED" or "INPUT_USER_DEACTIVATED" or "YOU_BLOCKED_USER";

    public bool IsUserUnreachable => IsUserUnreachableCode(Code);

    public TelegramActionException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }

    // Нормализованный код Telegram из tgengine: FLOOD_WAIT, USER_IS_BLOCKED, INTERNAL_ERROR...
    public string Code { get; }
}
