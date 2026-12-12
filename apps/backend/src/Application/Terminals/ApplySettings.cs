using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Application.Notifications;

namespace SessionInsights.Application.Terminals;

/// <summary>
/// The settings write of the API. Each field is applied only when it is present, so a request that sets one leaves the other as it is.
/// A request that sets neither is rejected with the terminal validation error, as this endpoint always answered.
/// </summary>
public sealed record ApplySettingsCommand(string? Terminal, bool? NotificationsEnabled) : ICommand<SettingsDto>;

public sealed class ApplySettingsCommandHandler(
    ITerminalSettings settings,
    INotificationSettingsWriter notificationWriter,
    ITerminalLauncher launcher,
    INotificationSettings notifications,
    IWindowsNotificationStateReader windowsState) : ICommandHandler<ApplySettingsCommand, SettingsDto>
{
    public ValueTask<SettingsDto> Handle(ApplySettingsCommand command, CancellationToken cancellationToken)
    {
        // Everything is checked before anything is written, so a rejected request changes nothing.
        var nothingToSet = command.Terminal is null && command.NotificationsEnabled is null;
        if (nothingToSet || (command.Terminal is not null && !TerminalOptions.IsValid(command.Terminal)))
        {
            throw new RequestValidationException("terminal is not a supported option.");
        }

        // The two settings live in two separate files, so no write can cover both. The switch goes last: when a write fails
        // the request fails, and a failed request never turns notifications on. A failure of the switch write after the terminal
        // was saved still leaves the new terminal in place; the caller sees the error and can send the request again.
        if (command.Terminal is not null)
        {
            settings.SetTerminal(command.Terminal);
        }

        if (command.NotificationsEnabled is { } enabled)
        {
            notificationWriter.SetEnabled(enabled);
        }

        return ValueTask.FromResult(SettingsMapper.Build(settings, launcher, notifications, windowsState));
    }
}
