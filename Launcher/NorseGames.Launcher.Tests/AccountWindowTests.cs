using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>The account area of the real window, against the stand-in sign-in service.</summary>
public class AccountWindowTests
{
    private static readonly HttpClient Http = new();

    private static (MainWindow Window, MainViewModel Launcher) Open(TestGame game, AccountService? account)
    {
        var launcher = new MainViewModel(game.Settings(), new PlaceholderSubscriptionService(), () => { },
            games: [game.Game], account: account);
        var window = new MainWindow { DataContext = launcher };
        window.Show();
        return (window, launcher);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "the launcher did not reach the expected state in time");
    }

    private static void Screenshot(Window window, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Screenshots");
        Directory.CreateDirectory(folder);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
    }

    private static AccountService Account(FakeSignInService service, ICredentialStore store) =>
        new(service.Settings(), store, Http, _ => Assert.Fail("the launcher's own forms need no browser"));

    [AvaloniaFact]
    public async Task The_player_signs_in_in_the_launcher_is_remembered_and_signs_out()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var store = new MemoryCredentialStore();
        var (window, launcher) = Open(game, Account(service, store));
        await launcher.RefreshAsync();
        Assert.True(window.FindControl<StackPanel>("AccountArea")!.IsVisible);
        Assert.True(window.FindControl<Button>("SignInButton")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Button>("SignUpButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Border>("AccountForm")!.IsVisible);
        Screenshot(window, "7-signed-out");

        // The form opens over the window: an address and a password, nothing about names or countries.
        launcher.ShowSignInCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<Border>("AccountForm")!.IsVisible);
        Assert.Equal("Sign in", window.FindControl<TextBlock>("AccountFormTitle")!.Text);
        Assert.True(window.FindControl<TextBox>("EmailBox")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<TextBox>("PasswordBox")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<TextBox>("FirstNameBox")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<ComboBox>("CountryBox")!.IsEffectivelyVisible);
        Assert.Equal('•', window.FindControl<TextBox>("PasswordBox")!.PasswordChar);

        // A wrong password stays on the form and says so.
        window.FindControl<TextBox>("EmailBox")!.Text = "elsa@example.test";
        window.FindControl<TextBox>("PasswordBox")!.Text = "not it";
        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.FormMessage.Length > 0);
        Assert.Equal("Wrong e-mail address or password.", window.FindControl<TextBlock>("FormMessage")!.Text);
        Assert.True(launcher.IsAccountFormOpen);
        Screenshot(window, "8-sign-in-refused");

        window.FindControl<TextBox>("PasswordBox")!.Text = FakeSignInService.ElsaPassword;
        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.IsSignedIn);
        Assert.False(window.FindControl<Border>("AccountForm")!.IsVisible);
        Assert.Equal("", launcher.FormPassword);
        Assert.Equal(("Elsa Bergman", "elsa@example.test"), (launcher.AccountName, launcher.AccountEmail));
        Assert.Equal("Elsa Bergman", window.FindControl<TextBlock>("AccountLabel")!.Text);
        Assert.False(window.FindControl<Button>("SignInButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Button>("SettingsButton")!.IsEffectivelyVisible);
        Screenshot(window, "9-signed-in");

        // Settings and signing out are in the menu under the name, which closes when one is chosen.
        var account = window.FindControl<Button>("AccountButton")!;
        account.Flyout!.ShowAt(account);
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "9-account-menu");
        var menu = (StackPanel)((Flyout)account.Flyout).Content!;
        Assert.Equal("Elsa Bergman", menu.Children.OfType<TextBlock>().First().Text);
        menu.Children.OfType<Button>().First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(account.Flyout.IsOpen);
        window.Close();

        // The next launcher opens signed in.
        var (again, next) = Open(game, Account(service, store));
        await next.RestoreAccountAsync();
        Assert.True(next.IsSignedIn);
        Assert.Equal("Elsa Bergman", next.AccountName);

        next.SignOutCommand.Execute(null);
        await WaitForAsync(() => service.Revoked.Count == 1);
        Assert.True(next.IsSignedOut);
        Assert.Null(store.Secret);
        Assert.True(again.FindControl<Button>("SignInButton")!.IsEffectivelyVisible);
        again.Close();
    }

    [AvaloniaFact]
    public async Task The_player_makes_an_account_in_the_launcher()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var store = new MemoryCredentialStore();
        var (window, launcher) = Open(game, Account(service, store));

        launcher.ShowSignUpCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Create your account", window.FindControl<TextBlock>("AccountFormTitle")!.Text);
        Assert.Equal("Create account", window.FindControl<Button>("FormSubmitButton")!.Content);
        var countries = window.FindControl<ComboBox>("CountryBox")!;
        Assert.True(countries.IsEffectivelyVisible);
        Assert.True(countries.ItemCount > 150);

        window.FindControl<TextBox>("FirstNameBox")!.Text = "Nils";
        window.FindControl<TextBox>("LastNameBox")!.Text = "Holm";
        window.FindControl<TextBox>("EmailBox")!.Text = "nils@example.test";
        countries.SelectedItem = Country.All.Single(country => country.Code == "NO");
        window.FindControl<TextBox>("PasswordBox")!.Text = "four quiet lakes";
        window.FindControl<TextBox>("PasswordAgainBox")!.Text = "four quiet lakez";
        Screenshot(window, "10-create-account");

        // Two different passwords never leave the launcher.
        launcher.SubmitAccountFormCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("The two passwords are not the same.", window.FindControl<TextBlock>("FormMessage")!.Text);
        Assert.Empty(service.SignUps);

        window.FindControl<TextBox>("PasswordAgainBox")!.Text = "four quiet lakes";
        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.IsSignedIn);
        Assert.False(launcher.IsAccountFormOpen);
        Assert.Equal("Nils Holm", window.FindControl<TextBlock>("AccountLabel")!.Text);
        Assert.Equal("NO", service.Users["nils@example.test"].Country);
        Assert.Contains("nils@example.test", window.FindControl<TextBlock>("AccountNotice")!.Text);
        Assert.Equal("", launcher.FormPassword + launcher.FormPasswordAgain);
        Screenshot(window, "11-account-made");
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_account_the_service_refuses_keeps_the_form_open_with_the_reason()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var (window, launcher) = Open(game, Account(service, new MemoryCredentialStore()));

        launcher.ShowSignUpCommand.Execute(null);
        launcher.FormFirstName = "Elsa";
        launcher.FormLastName = "Bergman";
        launcher.FormEmail = "elsa@example.test";
        launcher.FormCountry = Country.All.Single(country => country.Code == "SE");
        launcher.FormPassword = launcher.FormPasswordAgain = "four quiet lakes";
        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.FormMessage.Length > 0);

        Assert.StartsWith("No account could be made with this e-mail address.", launcher.FormMessage);
        Assert.True(launcher.IsSignUpForm);
        Assert.False(launcher.IsSignedIn);
        Assert.Equal("Elsa", launcher.FormFirstName);

        // Cancel closes it and forgets the passwords.
        launcher.CloseAccountFormCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.FindControl<Border>("AccountForm")!.IsVisible);
        Assert.Equal("", launcher.FormPassword + launcher.FormPasswordAgain);
        Assert.True(window.FindControl<Button>("SignInButton")!.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_player_asks_for_a_new_password_from_the_sign_in_form()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var (window, launcher) = Open(game, Account(service, new MemoryCredentialStore()));

        launcher.ShowSignInCommand.Execute(null);
        window.FindControl<TextBox>("EmailBox")!.Text = "elsa@example.test";
        window.FindControl<TextBox>("PasswordBox")!.Text = "half typed";
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<Button>("ForgotButton")!.IsEffectivelyVisible);

        // The address typed so far comes along; the password does not.
        launcher.ShowResetCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Reset your password", window.FindControl<TextBlock>("AccountFormTitle")!.Text);
        Assert.Equal("elsa@example.test", window.FindControl<TextBox>("EmailBox")!.Text);
        Assert.False(window.FindControl<TextBox>("PasswordBox")!.IsEffectivelyVisible);
        Assert.Equal("", launcher.FormPassword);
        Screenshot(window, "12-reset-password");

        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.IsResetSent);
        Assert.Equal(["elsa@example.test"], service.ResetRequests);
        Assert.Equal("Check your mail", window.FindControl<TextBlock>("AccountFormTitle")!.Text);
        Assert.False(window.FindControl<TextBox>("EmailBox")!.IsEffectivelyVisible);
        Screenshot(window, "13-reset-sent");

        // The button now leads back to signing in.
        launcher.SubmitAccountFormCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(launcher.IsSignInForm);
        Assert.Single(service.ResetRequests);
        window.Close();
    }

    [AvaloniaFact]
    public void A_launcher_that_is_not_set_up_for_accounts_shows_no_account_area()
    {
        using var game = new TestGame();
        var unset = new AccountService(new AccountSettings { Authority = new Uri(AccountSettings.DefaultAuthority), ClientId = "" },
            new MemoryCredentialStore(), Http, _ => { });
        var (window, launcher) = Open(game, unset);
        Assert.False(launcher.IsAccountAvailable);
        Assert.False(window.FindControl<StackPanel>("AccountArea")!.IsVisible);
        window.Close();
    }
}
