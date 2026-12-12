namespace Bookly.Application.Features.Auth.Shared;

public record UserResponse(
    Guid Id,
    string FirstName,
    string Email,
    IList<string> Roles);
