using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Tests.Persistence;

/// <summary>
/// Behaviour the stores must have. Runs against the in-memory fake and the real repositories (DynamoDB Local),
/// so the fake used by endpoint tests can't drift from the real thing.
/// </summary>
public abstract class StoreContract
{
    protected abstract IAccountStore Accounts { get; }

    protected abstract IGuildStore Guilds { get; }

    protected abstract ICharacterStore Characters { get; }

    protected abstract IConfigStore<GameVersion> GameVersions { get; }

    protected abstract IFriendStore Friends { get; }

    protected abstract IGiftStore Gifts { get; }

    protected abstract IPurchaseStore Purchases { get; }

    protected abstract IProblemReportStore Reports { get; }

    protected virtual void SkipIfUnavailable()
    {
    }

    [SkippableFact]
    public async Task Account_Rename_MovesTheName_AndATakenOneChangesNothing()
    {
        SkipIfUnavailable();
        var (one, other) = (NewAccount(), NewAccount());
        Assert.True((await Accounts.CreateAsync(one)).Success);
        Assert.True((await Accounts.CreateAsync(other)).Success);
        var loaded = (await Accounts.GetAsync(one.Id))!;
        var previous = loaded.Username;

        loaded.Username = other.Username.ToUpperInvariant();
        Assert.Equal(AccountRepository.UsernameTaken, (await Accounts.RenameAsync(loaded, previous)).ErrorCode);
        Assert.Equal(previous, (await Accounts.GetAsync(one.Id))!.Username);

        loaded = (await Accounts.GetAsync(one.Id))!;
        loaded.Username = Unique("renamed");
        Assert.True((await Accounts.RenameAsync(loaded, previous)).Success);
        Assert.Equal(one.Id, (await Accounts.GetByUsernameAsync(loaded.Username.ToUpperInvariant()))!.Id);
        Assert.Null(await Accounts.GetByUsernameAsync(previous));

        // Only the capitals: the name stays reserved as it is.
        var same = loaded.Username;
        loaded.Username = same.ToUpperInvariant();
        Assert.True((await Accounts.RenameAsync(loaded, same)).Success);
        Assert.Equal(loaded.Username, (await Accounts.GetByUsernameAsync(same))!.Username);
    }

    [SkippableFact]
    public async Task Account_Erase_FreesNameAndAddress_AndKeepsTheSignInFromMakingANewOne()
    {
        SkipIfUnavailable();
        var account = NewAccount();
        account.Auth0UserId = "auth0|" + Guid.NewGuid().ToString("N");
        Assert.True((await Accounts.CreateAsync(account)).Success);
        var loaded = (await Accounts.GetAsync(account.Id))!;
        var previous = loaded.Email;
        loaded.Email = Unique("mail") + "@example.test";
        Assert.True((await Accounts.SetEmailAsync(loaded, previous)).Success);

        var stale = (await Accounts.GetAsync(account.Id))!;
        stale.Version--;
        Assert.Equal(ErrorCodes.Conflict, (await Accounts.EraseAsync(stale)).ErrorCode);
        Assert.True((await Accounts.EraseAsync((await Accounts.GetAsync(account.Id))!)).Success);

        Assert.Null(await Accounts.GetAsync(account.Id));
        Assert.Null(await Accounts.GetByUsernameAsync(account.Username));
        Assert.Null(await Accounts.GetByEmailAsync(loaded.Email));
        Assert.Null(await Accounts.GetByAuth0UserIdAsync(account.Auth0UserId));
        var again = NewAccount();
        again.Auth0UserId = account.Auth0UserId;
        Assert.Equal(AccountRepository.Auth0UserTaken, (await Accounts.CreateAsync(again)).ErrorCode);
        again.Auth0UserId = null;
        again.Username = account.Username;
        Assert.True((await Accounts.CreateAsync(again)).Success);
    }

    [SkippableFact]
    public async Task Friends_Erase_LeavesNothing_AndCanBeRunAgain()
    {
        SkipIfUnavailable();
        var (one, other) = (NewAccount(), NewAccount());
        var link = FriendLink.Between(one, other);
        await Friends.SaveAsync([link]);
        for (var i = 0; i < 30; i++)
        {
            Assert.True((await Friends.SaveAsync([], new ChatMessage { FromId = one.Id, ToId = other.Id, Text = "Message " + i, SentAt = DateTime.UtcNow.AddSeconds(i) })).Success);
        }

        var ids = (await Friends.ListMessagesAsync(one.Id, other.Id, 100, null)).Select(m => m.Id).Append(link.Id).ToList();
        Assert.Equal(31, ids.Count);
        await Friends.EraseAsync(ids);
        await Friends.EraseAsync(ids);
        await Friends.EraseAsync([]);

        Assert.Empty(await Friends.ListMessagesAsync(one.Id, other.Id, 100, null));
        Assert.Empty(await Friends.ListLinksAsync(one.Id));
        Assert.Empty(await Friends.GetLinksAsync([link.Id]));
    }

    [SkippableFact]
    public async Task Gift_IsFoundByItsCode_AndGivenOnce()
    {
        SkipIfUnavailable();
        var (buyer, receiver) = (NewAccount(), NewAccount());
        var gift = new Gift { ProductId = "vaesen", ProductName = "Vaesen", Code = GiftCodes.Create(), BoughtBy = buyer.Id };
        Assert.True((await Gifts.CreateAsync(gift)).Success);
        Assert.Equal(ErrorCodes.Conflict, (await Gifts.CreateAsync(new Gift { ProductId = "vaesen", Code = gift.Code, BoughtBy = buyer.Id })).ErrorCode);
        Assert.Null(await Gifts.GetByCodeAsync(GiftCodes.Create()));

        Purchase Received() => new() { AccountId = receiver.Id, ProductId = "vaesen", Provider = "gift", Status = PurchaseStatus.Paid };
        var (first, second) = ((await Gifts.GetByCodeAsync(gift.Code))!, (await Gifts.GetByCodeAsync(gift.Code))!);
        first.State = second.State = GiftState.Used;
        Assert.True((await Gifts.GiveAsync(first, Received())).Success);
        Assert.Equal(ErrorCodes.Conflict, (await Gifts.GiveAsync(second, Received())).ErrorCode);

        Assert.Single(await Purchases.ListByAccountAsync(receiver.Id));
        Assert.Equal(GiftState.Used, Assert.Single(await Gifts.ListByBuyerAsync(buyer.Id)).State);

        // One that goes straight to a friend is new when it is given; a purchase that is there already stops both.
        var taken = (await Purchases.ListByAccountAsync(receiver.Id))[0];
        Gift Direct() => new() { ProductId = "vaesen", State = GiftState.Given, BoughtBy = buyer.Id, ReceivedBy = receiver.Id };
        var direct = Direct();
        var clash = Received();
        clash.Id = taken.Id;
        Assert.Equal(ErrorCodes.Conflict, (await Gifts.GiveAsync(direct, clash)).ErrorCode);
        Assert.Null(await Gifts.GetAsync(direct.Id));
        Assert.True((await Gifts.GiveAsync(Direct(), Received())).Success);
        Assert.Equal(2, (await Gifts.ListByBuyerAsync(buyer.Id)).Count);
    }

    [SkippableFact]
    public async Task Gifts_OfACampaign_AndProblemReports_AreListed()
    {
        SkipIfUnavailable();
        var campaign = Unique("campaign");
        Assert.True((await Gifts.CreateAsync(new Gift { ProductId = "vaesen", Code = GiftCodes.Create(), Campaign = campaign })).Success);
        Assert.Equal(campaign, Assert.Single(await Gifts.ListByCampaignAsync(campaign)).Campaign);

        var account = NewAccount();
        var report = new ProblemReport { AccountId = account.Id, Description = "It broke" };
        Assert.True((await Reports.CreateAsync(report)).Success);
        Assert.Equal("It broke", Assert.Single(await Reports.ListReportsAsync(account.Id)).Description);
        await Reports.EraseReportsAsync([report.Id]);
        Assert.Empty(await Reports.ListReportsAsync(account.Id));
    }

    [SkippableFact]
    public async Task Friends_LinksMessagesAndPresence_AreStored_AndAClashSavesNothing()
    {
        SkipIfUnavailable();
        var (one, other) = (NewAccount(), NewAccount());
        var (mine, theirs) = (FriendLink.Between(one, other), FriendLink.Between(other, one));
        mine.State = theirs.State = FriendState.Friends;
        Assert.True((await Friends.SaveAsync([mine, theirs])).Success);

        var start = new DateTime(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 5; i++)
        {
            theirs.Unread++;
            var message = new ChatMessage { FromId = i % 2 == 0 ? one.Id : other.Id, ToId = i % 2 == 0 ? other.Id : one.Id, Text = "Message " + i, SentAt = start.AddSeconds(i) };
            Assert.True((await Friends.SaveAsync([theirs], message)).Success);
        }

        var link = Assert.Single(await Friends.ListLinksAsync(other.Id));
        Assert.Equal((FriendState.Friends, 5, one.Username), (link.State, link.Unread, link.OtherName));
        Assert.Equal(2, (await Friends.GetLinksAsync([mine.Id, theirs.Id, "friendlink-none"])).Count);
        Assert.Equal(["Message 3", "Message 4"], (await Friends.ListMessagesAsync(one.Id, other.Id, 2, null)).Select(m => m.Text));
        Assert.Equal(["Message 1", "Message 2"], (await Friends.ListMessagesAsync(other.Id, one.Id, 2, start.AddSeconds(3))).Select(m => m.Text));

        // Read before someone else changed it: neither the link nor the message is saved.
        var stale = (await Friends.GetLinksAsync([mine.Id])).Single();
        mine.Unread = 1;
        Assert.True((await Friends.SaveAsync([mine])).Success);
        stale.Unread = 9;
        var lost = new ChatMessage { FromId = other.Id, ToId = one.Id, Text = "Lost", SentAt = start.AddSeconds(9) };
        Assert.Equal(ErrorCodes.Conflict, (await Friends.SaveAsync([stale], lost)).ErrorCode);
        Assert.Equal("Message 4", (await Friends.ListMessagesAsync(one.Id, other.Id, 1, null)).Single().Text);

        var presence = new Presence { Id = Presence.IdFor(one.Id), SeenAt = start, ActiveAt = start };
        Assert.True(await Friends.SavePresenceAsync(presence));
        var late = (await Friends.GetPresencesAsync([presence.Id])).Single();
        presence.Playing = "vaesen";
        presence.Choice = StatusChoice.Busy;
        Assert.True(await Friends.SavePresenceAsync(presence));
        // A sign of life read before the status was chosen does not undo the choice.
        Assert.False(await Friends.SavePresenceAsync(late));
        var stored = Assert.Single(await Friends.GetPresencesAsync([presence.Id, Presence.IdFor(other.Id)]));
        Assert.Equal(("vaesen", start, StatusChoice.Busy), (stored.Playing, stored.ActiveAt, stored.Choice));

        // Notifications are saved with the link they are about, or not at all.
        var inbox = new Inbox { Id = Inbox.IdFor(one.Id) };
        inbox.Add(NotificationKind.FriendAccepted, other, start);
        Assert.True((await Friends.SaveAsync([mine], null, [inbox])).Success);
        var old = (await Friends.GetInboxesAsync([inbox.Id])).Single();
        Assert.Equal((NotificationKind.FriendAccepted, other.Id, start), (old.Notifications[0].Kind, old.Notifications[0].AccountId, old.Notifications[0].CreatedAt));
        inbox.Notifications[0].Read = true;
        Assert.True((await Friends.SaveAsync([], null, [inbox])).Success);
        mine.Unread = 7;
        Assert.Equal(ErrorCodes.Conflict, (await Friends.SaveAsync([mine], null, [old])).ErrorCode);
        Assert.Equal(1, (await Friends.GetLinksAsync([mine.Id])).Single().Unread);
    }

    /// <summary>Unique values are unique per table, so tests sharing a database need their own.</summary>
    private static string Unique(string name, int length = 24) => $"{name}{Guid.NewGuid():N}"[..length];

    private static Account NewAccount(string? auth0UserId = null) => new()
    {
        Username = Unique("user_"),
        Email = "player@example.com",
        Auth0UserId = auth0UserId,
        GuildIds = [],
        Subscription = new AccountSubscription
        {
            Status = SubscriptionStatus.Active,
            Plan = "monthly",
            CurrentPeriodEnd = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        },
    };

    private async Task<(Guild Guild, Account Founder)> CreateGuildAsync()
    {
        var founder = NewAccount();
        Assert.True((await Accounts.CreateAsync(founder)).Success);

        var guild = new Guild { Name = Unique("Guild "), CreatedBy = founder.Id, MemberAccountIds = [founder.Id] };
        founder.GuildIds.Add(guild.Id);
        Assert.True((await Guilds.CreateAsync(guild, founder)).Success);
        return (guild, founder);
    }

    // ---- Accounts -------------------------------------------------------------------------------------------

    [SkippableFact]
    public async Task Account_Create_ThenGetById_RoundTripsAllFields()
    {
        SkipIfUnavailable();
        var account = NewAccount($"auth0|{Guid.NewGuid():N}");

        var created = await Accounts.CreateAsync(account);
        var loaded = await Accounts.GetAsync(account.Id);

        Assert.True(created.Success);
        Assert.NotNull(loaded);
        Assert.Equal(account.Username, loaded.Username);
        Assert.Equal(account.Auth0UserId, loaded.Auth0UserId);
        Assert.Equal(SubscriptionStatus.Active, loaded.Subscription.Status);
        Assert.Equal(account.Subscription.CurrentPeriodEnd, loaded.Subscription.CurrentPeriodEnd);
        Assert.Equal(1, loaded.Version);
        Assert.NotEqual(default, loaded.CreatedAt);
    }

    [SkippableFact]
    public async Task Account_GetByUsername_IsCaseInsensitive()
    {
        SkipIfUnavailable();
        var account = NewAccount();
        await Accounts.CreateAsync(account);

        Assert.Equal(account.Id, (await Accounts.GetByUsernameAsync(account.Username.ToUpperInvariant()))?.Id);
    }

    [SkippableFact]
    public async Task Account_GetByAuth0UserId_FindsTheLinkedAccount()
    {
        SkipIfUnavailable();
        var auth0UserId = $"google-oauth2|{Guid.NewGuid():N}";
        var account = NewAccount(auth0UserId);
        await Accounts.CreateAsync(account);

        Assert.Equal(account.Id, (await Accounts.GetByAuth0UserIdAsync(auth0UserId))?.Id);
    }

    [SkippableFact]
    public async Task Account_CreateWithTakenUsername_ReportsItAndStoresNothing()
    {
        SkipIfUnavailable();
        var first = NewAccount();
        await Accounts.CreateAsync(first);
        var duplicate = NewAccount();
        duplicate.Username = first.Username.ToLowerInvariant();

        var result = await Accounts.CreateAsync(duplicate);

        Assert.Equal(AccountRepository.UsernameTaken, result.ErrorCode);
        Assert.Null(await Accounts.GetAsync(duplicate.Id));
    }

    [SkippableFact]
    public async Task Account_CreateWithTakenAuth0UserId_ReportsItAndStoresNothing()
    {
        SkipIfUnavailable();
        var auth0UserId = $"auth0|{Guid.NewGuid():N}";
        await Accounts.CreateAsync(NewAccount(auth0UserId));
        var duplicate = NewAccount(auth0UserId);

        var result = await Accounts.CreateAsync(duplicate);

        Assert.Equal(AccountRepository.Auth0UserTaken, result.ErrorCode);
        Assert.Null(await Accounts.GetAsync(duplicate.Id));
        Assert.Null(await Accounts.GetByUsernameAsync(duplicate.Username));
    }

    // ---- Guilds ---------------------------------------------------------------------------------------------

    [SkippableFact]
    public async Task Guild_Create_StoresGuildAndFoundersMembership()
    {
        SkipIfUnavailable();
        var (guild, founder) = await CreateGuildAsync();

        var loadedGuild = await Guilds.GetAsync(guild.Id);
        var loadedFounder = await Accounts.GetAsync(founder.Id);

        Assert.Equal(guild.Name, loadedGuild?.Name);
        Assert.Equal([founder.Id], loadedGuild?.MemberAccountIds);
        Assert.Equal(founder.Id, loadedGuild?.CreatedBy);
        Assert.Equal([guild.Id], loadedFounder?.GuildIds);
        Assert.Equal(2, loadedFounder?.Version);
        Assert.Equal(guild.Id, (await Guilds.GetByNameAsync(guild.Name.ToUpperInvariant()))?.Id);
    }

    [SkippableFact]
    public async Task Guild_CreateWithTakenName_StoresNothing()
    {
        SkipIfUnavailable();
        var (existing, _) = await CreateGuildAsync();
        var founder = NewAccount();
        await Accounts.CreateAsync(founder);
        var duplicate = new Guild { Name = existing.Name.ToLowerInvariant(), MemberAccountIds = [founder.Id] };
        founder.GuildIds.Add(duplicate.Id);

        var result = await Guilds.CreateAsync(duplicate, founder);

        Assert.Equal(GuildRepository.NameTaken, result.ErrorCode);
        Assert.Null(await Guilds.GetAsync(duplicate.Id));
        Assert.Empty((await Accounts.GetAsync(founder.Id))!.GuildIds);
    }

    [SkippableFact]
    public async Task Guild_SaveBasedOnAnOldVersion_IsRejected()
    {
        SkipIfUnavailable();
        var (guild, _) = await CreateGuildAsync();
        var first = (await Guilds.GetAsync(guild.Id))!;
        var second = (await Guilds.GetAsync(guild.Id))!;

        first.Name = first.Name + "!";
        Assert.True((await Guilds.SaveAsync(first, [])).Success);
        var stale = await Guilds.SaveAsync(second, []);

        Assert.Equal(ErrorCodes.Conflict, stale.ErrorCode);
    }

    [SkippableFact]
    public async Task Guild_Delete_RemovesGuildAndCharacters_AndFreesTheirNames()
    {
        SkipIfUnavailable();
        var (guild, founder) = await CreateGuildAsync();
        var character = new Character { GuildId = guild.Id, Name = Unique("Astrid "), FirstName = "Astrid", LastName = "Falk" };
        guild = (await Guilds.GetAsync(guild.Id))!;
        guild.CharacterIds.Add(character.Id);
        Assert.True((await Guilds.CreateCharacterAsync(guild, character)).Success);

        guild = (await Guilds.GetAsync(guild.Id))!;
        founder = (await Accounts.GetAsync(founder.Id))!;
        founder.GuildIds.Clear();
        var result = await Guilds.DeleteAsync(guild, [(await Characters.GetAsync(character.Id))!], [founder]);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Null(await Guilds.GetAsync(guild.Id));
        Assert.Null(await Guilds.GetByNameAsync(guild.Name));
        Assert.Null(await Characters.GetAsync(character.Id));
        Assert.Null(await Characters.GetByNameAsync(character.Name));
        Assert.Empty((await Accounts.GetAsync(founder.Id))!.GuildIds);

        // The name can be used again.
        var again = new Guild { Name = guild.Name, CreatedBy = founder.Id, MemberAccountIds = [founder.Id] };
        founder = (await Accounts.GetAsync(founder.Id))!;
        founder.GuildIds.Add(again.Id);
        Assert.True((await Guilds.CreateAsync(again, founder)).Success);
    }

    [SkippableFact]
    public async Task Guild_SaveWithAccount_FailsWhollyWhenTheAccountChanged()
    {
        SkipIfUnavailable();
        var (guild, _) = await CreateGuildAsync();
        var member = NewAccount();
        await Accounts.CreateAsync(member);
        var staleMember = (await Accounts.GetAsync(member.Id))!;
        var loadedGuild = (await Guilds.GetAsync(guild.Id))!;

        // Someone else changes the account first.
        var concurrent = (await Accounts.GetAsync(member.Id))!;
        concurrent.GuildIds.Add("guild-00000000-0000-4000-8000-000000000000");
        Assert.True((await Guilds.SaveAsync((await Guilds.GetAsync(guild.Id))!, [concurrent])).Success);

        loadedGuild.MemberAccountIds.Add(staleMember.Id);
        staleMember.GuildIds.Add(guild.Id);
        var result = await Guilds.SaveAsync(loadedGuild, [staleMember]);

        Assert.Equal(ErrorCodes.Conflict, result.ErrorCode);
        Assert.DoesNotContain(member.Id, (await Guilds.GetAsync(guild.Id))!.MemberAccountIds);
    }

    // ---- Characters -----------------------------------------------------------------------------------------

    [SkippableFact]
    public async Task Character_Create_StoresCharacterAndGuildsList()
    {
        SkipIfUnavailable();
        var (guild, founder) = await CreateGuildAsync();
        var loadedGuild = (await Guilds.GetAsync(guild.Id))!;
        var character = new Character { GuildId = guild.Id, Name = Unique("Ingrid", 16), CreatedBy = founder.Id };
        loadedGuild.CharacterIds.Add(character.Id);

        Assert.True((await Guilds.CreateCharacterAsync(loadedGuild, character)).Success);

        Assert.Equal(character.Name, (await Characters.GetAsync(character.Id))?.Name);
        Assert.Equal([character.Id], (await Guilds.GetAsync(guild.Id))?.CharacterIds);
        Assert.Equal([character.Id], (await Characters.ListByGuildAsync(guild.Id)).Select(c => c.Id));
        Assert.Equal([character.Id], (await Characters.GetManyAsync([character.Id])).Select(c => c.Id));
    }

    [SkippableFact]
    public async Task Character_CreateWithTakenName_StoresNothing()
    {
        SkipIfUnavailable();
        var (guild, _) = await CreateGuildAsync();
        var name = Unique("Johan", 16);
        var first = (await Guilds.GetAsync(guild.Id))!;
        var character = new Character { GuildId = guild.Id, Name = name };
        first.CharacterIds.Add(character.Id);
        await Guilds.CreateCharacterAsync(first, character);

        var second = (await Guilds.GetAsync(guild.Id))!;
        var duplicate = new Character { GuildId = guild.Id, Name = name.ToUpperInvariant() };
        second.CharacterIds.Add(duplicate.Id);
        var result = await Guilds.CreateCharacterAsync(second, duplicate);

        Assert.Equal(CharacterRepository.NameTaken, result.ErrorCode);
        Assert.Null(await Characters.GetAsync(duplicate.Id));
        Assert.Equal([character.Id], (await Guilds.GetAsync(guild.Id))?.CharacterIds);
    }

    private async Task<(Guild Guild, Character Character)> CreateCharacterAsync(string? name = null)
    {
        var (guild, founder) = await CreateGuildAsync();
        var loadedGuild = (await Guilds.GetAsync(guild.Id))!;
        var character = new Character
        {
            GuildId = guild.Id,
            Name = name ?? Unique("Astrid", 16),
            FirstName = "Astrid",
            LastName = "Falk",
            Class = "Occultist",
            HealthPoints = 42,
            CreatedBy = founder.Id,
        };
        loadedGuild.CharacterIds.Add(character.Id);
        Assert.True((await Guilds.CreateCharacterAsync(loadedGuild, character)).Success);
        return (loadedGuild, character);
    }

    [SkippableFact]
    public async Task Character_RoundTripsAllFields_AndIsFoundByName()
    {
        SkipIfUnavailable();
        var (_, character) = await CreateCharacterAsync();

        var loaded = await Characters.GetByNameAsync(character.Name.ToUpperInvariant());

        Assert.NotNull(loaded);
        Assert.Equal(character.Id, loaded.Id);
        Assert.Equal("Astrid", loaded.FirstName);
        Assert.Equal("Falk", loaded.LastName);
        Assert.Equal("Occultist", loaded.Class);
        Assert.Equal(42, loaded.HealthPoints);
    }

    [SkippableFact]
    public async Task Character_Update_SavesChanges_AndRejectsStaleVersions()
    {
        SkipIfUnavailable();
        var (_, character) = await CreateCharacterAsync();
        var first = (await Characters.GetAsync(character.Id))!;
        var stale = (await Characters.GetAsync(character.Id))!;

        first.HealthPoints = 7;
        Assert.True((await Characters.UpdateAsync(first, first.Name)).Success);
        stale.Class = "Doctor";
        var conflict = await Characters.UpdateAsync(stale, stale.Name);

        Assert.Equal(ErrorCodes.Conflict, conflict.ErrorCode);
        var loaded = (await Characters.GetAsync(character.Id))!;
        Assert.Equal(7, loaded.HealthPoints);
        Assert.Equal("Occultist", loaded.Class);
        Assert.Equal(2, loaded.Version);
    }

    [SkippableFact]
    public async Task Character_Rename_MovesTheNameReservation()
    {
        SkipIfUnavailable();
        var (_, character) = await CreateCharacterAsync();
        var loaded = (await Characters.GetAsync(character.Id))!;
        var oldName = loaded.Name;
        loaded.Name = Unique("Renamed", 16);

        Assert.True((await Characters.UpdateAsync(loaded, oldName)).Success);

        Assert.Equal(character.Id, (await Characters.GetByNameAsync(loaded.Name))?.Id);
        Assert.Null(await Characters.GetByNameAsync(oldName));
    }

    [SkippableFact]
    public async Task Character_RenameToATakenName_ChangesNothing()
    {
        SkipIfUnavailable();
        var (_, taken) = await CreateCharacterAsync();
        var (_, character) = await CreateCharacterAsync();
        var loaded = (await Characters.GetAsync(character.Id))!;
        var oldName = loaded.Name;
        loaded.Name = taken.Name.ToUpperInvariant();

        var result = await Characters.UpdateAsync(loaded, oldName);

        Assert.Equal(CharacterRepository.NameTaken, result.ErrorCode);
        Assert.Equal(oldName, (await Characters.GetAsync(character.Id))?.Name);
        Assert.Equal(character.Id, (await Characters.GetByNameAsync(oldName))?.Id);
    }

    [SkippableFact]
    public async Task Character_Delete_RemovesItFromGuild_AndFreesTheName()
    {
        SkipIfUnavailable();
        var (guild, character) = await CreateCharacterAsync();
        var loadedGuild = (await Guilds.GetAsync(guild.Id))!;
        var loadedCharacter = (await Characters.GetAsync(character.Id))!;
        loadedGuild.CharacterIds.Remove(character.Id);

        Assert.True((await Guilds.DeleteCharacterAsync(loadedGuild, loadedCharacter)).Success);

        Assert.Null(await Characters.GetAsync(character.Id));
        Assert.Null(await Characters.GetByNameAsync(character.Name));
        Assert.Empty((await Guilds.GetAsync(guild.Id))!.CharacterIds);

        // The name can be used again.
        var reuseGuild = (await Guilds.GetAsync(guild.Id))!;
        var reused = new Character { GuildId = guild.Id, Name = character.Name };
        reuseGuild.CharacterIds.Add(reused.Id);
        Assert.True((await Guilds.CreateCharacterAsync(reuseGuild, reused)).Success);
    }

    [SkippableFact]
    public async Task Lookups_ForUnknownValues_ReturnNull()
    {
        SkipIfUnavailable();

        Assert.Null(await Accounts.GetAsync(new Account().Id));
        Assert.Null(await Accounts.GetByUsernameAsync(Unique("nobody")));
        Assert.Null(await Guilds.GetAsync(new Guild().Id));
        Assert.Null(await Guilds.GetByNameAsync(Unique("No guild ")));
        Assert.Null(await Characters.GetAsync(new Character().Id));
        Assert.Null(await Characters.GetByNameAsync(Unique("Nobody", 16)));
        Assert.Empty(await Characters.ListByGuildAsync(new Guild().Id));
    }

    [SkippableFact]
    public async Task Config_IsOneDocument_SavedWithVersionChecks()
    {
        SkipIfUnavailable();

        // The table is shared by the tests of a run, so the document may exist already.
        var config = await GameVersions.GetAsync() ?? new Config<GameVersion>();
        var platform = Unique("Platform");
        config.Value.Platforms[platform] = new PlatformReleases
        {
            Releases = [new GameRelease { Version = "1.2.3", ReleaseDate = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), Required = true }],
        };
        Assert.True((await GameVersions.SaveAsync(config)).Success);

        var first = await GameVersions.GetAsync();
        var second = await GameVersions.GetAsync();
        Assert.Equal(Config<GameVersion>.FixedId, first!.Id);
        var release = Assert.Single(first.Value.Platforms[platform].Releases);
        Assert.Equal("1.2.3", release.Version);
        Assert.True(release.Required);
        Assert.Equal(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), release.ReleaseDate);

        // Two writers that read the same version: the second one loses.
        first.Value.Platforms[platform].Releases[0].Withdrawn = true;
        Assert.True((await GameVersions.SaveAsync(first)).Success);
        var stale = await GameVersions.SaveAsync(second!);
        Assert.False(stale.Success);
        Assert.Equal(ErrorCodes.Conflict, stale.ErrorCode);
    }
}
