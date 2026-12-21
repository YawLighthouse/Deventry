namespace Deventry.Core.Auth;

/// <summary>The output of <c>claude auth status</c> (DESIGN.md §11, "Detecting").</summary>
public sealed record AuthStatus(
    bool LoggedIn,
    string? AuthMethod,
    string? ApiProvider,
    string? Email,
    string? OrganizationName,
    string? SubscriptionType,
    string? ConfigDirectory,
    string? ProjectsDirectory);
