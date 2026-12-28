namespace GtKram.Application.Services;

public interface ICurrentUser
{
    Guid? Id { get; }
    string? Email { get; }
    bool IsAdmin { get; }
}