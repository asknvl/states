namespace states.Exceptions
{
    public abstract class DomainException : Exception
    {
        protected DomainException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }
}
