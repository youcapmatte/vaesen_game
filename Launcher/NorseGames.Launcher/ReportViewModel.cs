using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>What a problem can be about: a game, or the launcher.</summary>
/// <param name="Logs">Where its logs are on this computer.</param>
public sealed record ReportSubject(string Id, string Name, string Version, IReadOnlyList<string> Logs)
{
    public override string ToString() => Name;
}

/// <summary>Telling Norse Games about a problem, with the logs if the player wants.</summary>
/// <param name="subjects">The games and the launcher, the one the player is looking at first.</param>
/// <param name="collect">Makes the zip of the logs.</param>
public sealed partial class ReportViewModel(IReportClient client, Func<IReadOnlyList<ReportSubject>> subjects, Func<IReadOnlyList<string>, byte[]?> collect) : ObservableObject
{
    public const int MaxLength = 4000;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private IReadOnlyList<ReportSubject> _subjects = [];
    [ObservableProperty] private ReportSubject? _subject;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _description = "";

    [ObservableProperty] private bool _withLogs = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isSending;

    [ObservableProperty] private string _message = "";

    /// <summary>The report got through: what the player sees instead of the form.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSent), nameof(IsWriting))]
    private string _thanks = "";

    public bool IsSent => Thanks.Length > 0;
    public bool IsWriting => !IsSent;

    [RelayCommand]
    public void Open()
    {
        Subjects = subjects();
        Subject = Subjects.Count > 0 ? Subjects[0] : null;
        // What was written and not sent is still there.
        if (IsSent)
            Description = "";
        Thanks = Message = "";
        WithLogs = true;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    private bool CanSend() => !IsSending && Description.Trim().Length >= 10;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (Subject is not { } subject)
            return;
        IsSending = true;
        Message = "";
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var token = work.Token;
            var report = new ProblemReport(subject.Id, subject.Version, MainViewModel.LauncherVersion.ToString(),
                GamePlatform.Current + ", " + ReportLogs.Computer, Description.Trim());
            var (id, logsSent, hadLogs) = await Task.Run(async () =>
            {
                var logs = WithLogs ? collect(subject.Logs) : null;
                var (number, sent) = await client.SendAsync(report, logs, token);
                return (number, sent, logs is not null);
            }, token);
            Thanks = hadLogs && !logsSent
                ? Texts.T("Thank you. We got your report, but not the log files. Its number is {0}.", id)
                : Texts.T("Thank you. We got your report. Its number is {0}.", id);
        }
        catch (ApiException e)
        {
            Message = e.Message;
        }
        catch (OperationCanceledException)
        {
            Message = Texts.T("The servers cannot be reached right now.");
        }
        finally
        {
            IsSending = false;
        }
    }
}
