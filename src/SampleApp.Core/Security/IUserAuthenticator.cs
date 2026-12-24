namespace SampleApp.Core.Security;

public interface IUserAuthenticator
{
    Task<AuthenticationResult> AuthenticateAsync(string userName, string password, CancellationToken cancellationToken = default);
}
