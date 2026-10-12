namespace states.Exceptions.MassActions
{
    /// <summary>Невалидный запрос масс-действия → 400 (см. ExceptionMiddleware).</summary>
    public class MassActionValidationException : DomainException
    {
        public MassActionValidationException(string message) : base(message)
        {
        }
    }

    /// <summary>Конфликт состояния: у тенанта уже идёт масс-действие → 409.</summary>
    public class MassActionConflictException : DomainException
    {
        public MassActionConflictException(string message) : base(message)
        {
        }
    }
}
