using System.IO;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// excluded-sessions.json cannot be read, as opposed to a failure to write it, so that a message can name the file (#743). The text
/// is fixed: a file exception would name the path, which holds the user name (ADR-0008).
/// </summary>
internal sealed class ExcludedSessionsUnreadableException() : IOException("The list of the app's own sessions cannot be read.");
