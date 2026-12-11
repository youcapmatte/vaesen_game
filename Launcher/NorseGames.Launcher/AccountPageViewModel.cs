using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>What the player is changing on the account page.</summary>
public enum AccountChange
{
    None,
    NorseId,
    Email,
    TwoStepOn,
    TwoStepOff,
    SignOutEverywhere,
    Delete,
}

/// <summary>The player's account: what it is, and changing it, one thing at a time.</summary>
/// <param name="sendPasswordLink">Asks for the mail with which a new password is chosen, to this address.</param>
/// <param name="signedOut">The account is signed out here now. With true it is gone, and with false the player signs in again.</param>
/// <param name="changed">The NorseID or the address is another now.</param>
public sealed partial class AccountPageViewModel(IAccountClient client, Func<string, Task> sendPasswordLink, Func<bool, Task> signedOut, Action<AccountDetails> changed) : ObservableObject
{
    [ObservableProperty] private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded), nameof(NorseIdNote), nameof(CanChangeNorseId), nameof(EmailNote), nameof(TwoStepText), nameof(CreatedText),
        nameof(IsManaged), nameof(IsTwoStep), nameof(CanTurnOnTwoStep), nameof(HasTwoStep), nameof(GuildsNote), nameof(CanDelete))]
    private AccountDetails? _details;

    public bool IsLoaded => Details is not null;
    /// <summary>The address, the second step and deletion can be changed here.</summary>
    public bool IsManaged => Details is { Managed: true };
    public bool IsTwoStep => Details is { TwoStep: true };
    public bool CanTurnOnTwoStep => Details is { Managed: true, TwoStep: false, TwoStepAvailable: true };
    public bool HasTwoStep => IsManaged && (IsTwoStep || CanTurnOnTwoStep);

    public bool CanChangeNorseId => Details is { } details && !(details.NorseIdChangeableAt > DateTimeOffset.UtcNow);
    public string NorseIdNote => Details is { NorseIdChangeableAt: { } at } && at > DateTimeOffset.UtcNow
        ? Texts.T("You can change it again on {0}.", Texts.Day(at))
        : Texts.T("What friends and guilds know you by.");

    public string EmailNote => Details is { EmailVerified: false } ? Texts.T("Not confirmed yet. Open the link in the mail we sent you.") : "";
    public string TwoStepText => IsTwoStep
        ? Texts.T("On. Signing in asks for a code from your authenticator app.")
        : Texts.T("Off. Turn it on to need a code from an app on your phone as well as your password.");
    public string CreatedText => Details is { } details ? Texts.T("Player since {0}", Texts.Day(details.CreatedAt)) : "";

    private IReadOnlyList<LedGuild> Guilds => Details?.LeadsGuilds ?? [];
    public bool CanDelete => IsManaged && Guilds.Count == 0;
    public string GuildsNote => Guilds.Count == 0 ? ""
        : Texts.T("You lead {0}. Hand it over or close it in the game first.", string.Join(", ", Guilds.Select(guild => guild.Name)));

    /// <summary>What came of the last thing the player did.</summary>
    [ObservableProperty] private string _notice = "";
    /// <summary>Why the account cannot be shown, or why a change was not made.</summary>
    [ObservableProperty] private string _message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanging), nameof(IsOverview), nameof(ChangeTitle), nameof(ChangeText), nameof(ChangeButton), nameof(IsValueAsked), nameof(ValueLabel),
        nameof(IsPasswordAsked), nameof(IsDangerous))]
    private AccountChange _change;

    public bool IsChanging => Change != AccountChange.None;
    public bool IsOverview => !IsChanging;
    public bool IsValueAsked => Change is AccountChange.NorseId or AccountChange.Email or AccountChange.Delete;
    public bool IsPasswordAsked => Change is not (AccountChange.None or AccountChange.NorseId);
    public bool IsDangerous => Change == AccountChange.Delete;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private string _value = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private string _password = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private bool _isWorking;

    public bool IsIdle => !IsWorking;

    public string ChangeTitle => Change switch
    {
        AccountChange.NorseId => Texts.T("Change your NorseID"),
        AccountChange.Email => Texts.T("Change your e-mail address"),
        AccountChange.TwoStepOn => Texts.T("Turn on two-step sign-in"),
        AccountChange.TwoStepOff => Texts.T("Turn off two-step sign-in"),
        AccountChange.SignOutEverywhere => Texts.T("Sign out everywhere"),
        AccountChange.Delete => Texts.T("Delete your account"),
        _ => "",
    };

    public string ChangeText => Change switch
    {
        AccountChange.NorseId => Texts.T("Your friends and guilds see the new one at once. You can change it again after 30 days."),
        AccountChange.Email => Texts.T("You sign in with the new address from now on. We send it a mail with a link to confirm it."),
        AccountChange.TwoStepOn => Texts.T("You need an authenticator app on your phone. You connect it the next time you sign in, here or on another computer."),
        AccountChange.TwoStepOff => Texts.T("Your password alone is then enough to sign in."),
        AccountChange.SignOutEverywhere => Texts.T("Every launcher and game that is signed in as you is signed out, this one too."),
        AccountChange.Delete => Texts.T("Your characters, friends, messages and everything you have bought are gone, and a subscription ends. This cannot be undone. Type your NorseID to show that you mean it."),
        _ => "",
    };

    public string ChangeButton => Change switch
    {
        AccountChange.TwoStepOn => Texts.T("Turn on"),
        AccountChange.TwoStepOff => Texts.T("Turn off"),
        AccountChange.SignOutEverywhere => Texts.T("Sign out everywhere"),
        AccountChange.Delete => Texts.T("Delete my account"),
        _ => Texts.T("Save"),
    };

    public string ValueLabel => Change == AccountChange.Email ? Texts.T("New e-mail address") : Change == AccountChange.Delete ? Texts.T("Your NorseID") : Texts.T("New NorseID");

    public async Task OpenAsync()
    {
        IsOpen = true;
        Begin(AccountChange.None);
        Notice = "";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        Message = "";
        await DoAsync(async ct => Details = await Task.Run(() => client.GetAsync(ct), ct));
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        Begin(AccountChange.None);
    }

    /// <summary>Signed out: nothing of the account is left on the page.</summary>
    internal void Forget()
    {
        Close();
        Details = null;
        Notice = "";
    }

    [RelayCommand]
    private void Begin(AccountChange change)
    {
        if (IsWorking)
            return;
        Change = change;
        Value = Password = Message = "";
        if (change != AccountChange.None)
            Notice = "";
    }

    private bool CanSubmit() => IsChanging && !IsWorking && (!IsValueAsked || Value.Trim().Length > 0) && (!IsPasswordAsked || Password.Length > 0);

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SubmitAsync()
    {
        var change = Change;
        var (value, password) = (Value.Trim(), Password);
        Message = "";
        var gone = false;
        var signOut = false;
        var done = await DoAsync(async ct =>
        {
            switch (change)
            {
                case AccountChange.NorseId:
                    Details = await Task.Run(() => client.ChangeNorseIdAsync(value, ct), ct);
                    Notice = Texts.T("You are {0} now.", Details.NorseId);
                    changed(Details);
                    break;
                case AccountChange.Email:
                    Details = await Task.Run(() => client.ChangeEmailAsync(value, password, ct), ct);
                    Notice = Texts.T("We sent a mail to {0}. Open it to confirm the address.", Details.Email);
                    changed(Details);
                    break;
                case AccountChange.TwoStepOn or AccountChange.TwoStepOff:
                    Details = await Task.Run(() => client.SetTwoStepAsync(change == AccountChange.TwoStepOn, password, ct), ct);
                    Notice = change == AccountChange.TwoStepOn
                        ? Texts.T("Two-step sign-in is on. Sign out and in again to connect your app now.")
                        : Texts.T("Two-step sign-in is off.");
                    break;
                case AccountChange.SignOutEverywhere:
                    await Task.Run(() => client.SignOutEverywhereAsync(password, ct), ct);
                    signOut = true;
                    break;
                case AccountChange.Delete:
                    await Task.Run(() => client.DeleteAsync(password, value, ct), ct);
                    gone = signOut = true;
                    break;
            }
        });
        Password = "";
        if (!done)
            return;
        Begin(AccountChange.None);
        if (signOut)
            await signedOut(gone);
    }

    /// <summary>The same mail as from the sign-in form: the password itself is never typed here.</summary>
    [RelayCommand]
    private async Task ChangePasswordAsync()
    {
        if (Details is not { } details)
            return;
        Notice = Message = "";
        try
        {
            await Task.Run(() => sendPasswordLink(details.Email));
            Notice = Texts.T("We sent a mail to {0} with a link to choose a new password.", details.Email);
        }
        catch (SignInException e)
        {
            Message = e.Message;
        }
    }

    /// <summary>Everything that is kept about the player, or null with <see cref="Message"/> saying why not.</summary>
    internal async Task<string?> GetDataAsync()
    {
        Notice = Message = "";
        string? data = null;
        await DoAsync(async ct => data = await Task.Run(() => client.GetDataAsync(ct), ct));
        return data;
    }

    private async Task<bool> DoAsync(Func<CancellationToken, Task> work)
    {
        IsWorking = true;
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await work(patience.Token);
            return true;
        }
        catch (ApiException e)
        {
            Message = e.Code == ApiException.WrongPassword ? Texts.T("That is not your password.") : e.Message;
            return false;
        }
        catch (OperationCanceledException)
        {
            Message = Texts.T("The servers cannot be reached right now.");
            return false;
        }
        finally
        {
            IsWorking = false;
        }
    }
}
