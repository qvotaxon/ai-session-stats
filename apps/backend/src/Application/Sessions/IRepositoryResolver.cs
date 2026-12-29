using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

public interface IRepositoryResolver
{
    /// <summary>
    /// The identity of a session's working folder as it is on disk now, or null when the folder is blank, relative, gone or cannot
    /// be reached. Nothing is cached or stored; ask once per distinct folder.
    /// </summary>
    RepositoryIdentity? Resolve(string? folder);
}
