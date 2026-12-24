using SampleApp.Core.Domain;

namespace SampleApp.Core.Security;

public sealed record AuthenticatedUser(int Id, string UserName, string DisplayName, UserRole Role);
