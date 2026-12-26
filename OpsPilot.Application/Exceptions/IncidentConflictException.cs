
namespace OpsPilot.Application.Exceptions;

public class IncidentConflictException : Exception
{
    public IncidentConflictException(string message)
        : base(message)
    {
    }
}
