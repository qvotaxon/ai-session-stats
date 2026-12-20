namespace SessionInsights.Desktop;

// None: nothing listens at the port, on any address. Installed: only the installed server does, on 127.0.0.1. Other:
// anything else, including every lookup that failed.
public enum ListenerState
{
    None,
    Installed,
    Other,
}
