using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>Who a gift is for: a friend, or whoever gets the code.</summary>
/// <param name="AccountId">Null: the buyer gets a code to give away.</param>
public sealed record GiftReceiver(string? AccountId, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Codes: using one, and what the player has bought for others.</summary>
/// <param name="redeemed">Something came into the player's library.</param>
public sealed partial class GiftsViewModel(IStoreClient store, Func<Task> redeemed) : ObservableObject
{
    [ObservableProperty] private bool _isOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RedeemCommand))]
    private string _code = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RedeemCommand))]
    private bool _isWorking;

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isMessageBad;

    public ObservableCollection<GiftViewModel> Gifts { get; } = [];
    [ObservableProperty] private bool _hasGifts;
    /// <summary>Why the gifts cannot be listed, or empty.</summary>
    [ObservableProperty] private string _giftsMessage = "";

    [RelayCommand]
    public async Task OpenAsync()
    {
        Code = Message = "";
        IsOpen = true;
        await LoadAsync();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    internal void Forget()
    {
        IsOpen = false;
        Code = Message = GiftsMessage = "";
        Gifts.Clear();
        HasGifts = false;
    }

    internal async Task LoadAsync()
    {
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = work.Token;
            var gifts = await Task.Run(() => store.GetGiftsAsync(token), token);
            FriendsViewModel.Update(Gifts, gifts.Select(gift => new GiftViewModel(gift)).ToList());
            HasGifts = Gifts.Count > 0;
            GiftsMessage = "";
        }
        catch (StoreException e)
        {
            GiftsMessage = e.Message;
        }
        catch (OperationCanceledException)
        {
            GiftsMessage = Texts.T("The store cannot be reached right now.");
        }
    }

    private bool CanRedeem() => !IsWorking && Code.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanRedeem))]
    private async Task RedeemAsync()
    {
        IsWorking = true;
        Message = "";
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = work.Token;
            var code = Code.Trim();
            var got = await Task.Run(() => store.RedeemAsync(code, token), token);
            Code = "";
            IsMessageBad = false;
            Message = Texts.T("{0} is in your library now.", got.ProductName);
            await redeemed();
        }
        catch (StoreException e)
        {
            IsMessageBad = true;
            Message = e.Message;
        }
        catch (OperationCanceledException)
        {
            IsMessageBad = true;
            Message = Texts.T("The store cannot be reached right now.");
        }
        finally
        {
            IsWorking = false;
        }
    }
}

public sealed record GiftViewModel(StoreGift Gift)
{
    public string Name => Gift.ProductName;
    /// <summary>The code, while somebody can still use it.</summary>
    public string Code => Gift.State == StoreGiftState.Unused ? Gift.Code ?? "" : "";
    public bool HasCode => Code.Length > 0;

    public string StateText => Gift.State switch
    {
        StoreGiftState.Given when Gift.To is { } to => Texts.T("Given to {0}", to),
        StoreGiftState.Given => Texts.T("Given away"),
        StoreGiftState.Used => Gift.UsedBy is { } by ? Texts.T("Used by {0}", by) : Texts.T("Used"),
        StoreGiftState.Refunded => Texts.T("Paid back"),
        _ => Texts.T("Not used yet"),
    } + "  ·  " + Texts.Day(Gift.Bought);
}
