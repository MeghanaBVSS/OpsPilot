
namespace OpsPilot.Application.Exceptions;

public class LogValidationException : Exception
{
    public LogValidationException(string message)
        : base(message)
    {
    }
}
