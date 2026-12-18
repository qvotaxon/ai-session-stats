namespace SessionInsights.Open;

// None: nothing listens on 127.0.0.1 at the port. Installed: only the installed server does. Other: anything else,
// including every lookup that failed.
internal enum ListenerState
{
    None,
    Installed,
    Other,
}
