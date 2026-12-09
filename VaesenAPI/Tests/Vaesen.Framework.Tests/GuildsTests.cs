using System.Net;
using System.Net.Http.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Tests.Fakes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Vaesen.Framework.Tests;

/// <summary>Guild endpoints (open in Development, which is what the test host runs as).</summary>
public sealed class GuildsTests : IAsyncLifetime
{
    private const string Guilds = "/api/guilds";

    private VaesenApiFactory _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new VaesenApiFactory();
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<Account> CreateAccountAsync(string username) =>
        (await (await _client.PostAsJsonAsync("/api/accounts", new { username })).ReadResultAsync<Account>()).Result!;

    private async Task<Account> GetAccountAsync(string accountId) =>
        (await (await _client.GetAsync($"/api/accounts/{accountId}")).ReadResultAsync<Account>()).Result!;

    private async Task<Guild> GetGuildAsync(string guildId) =>
        (await (await _client.GetAsync($"{Guilds}/{guildId}")).ReadResultAsync<Guild>()).Result!;

    private async Task<Guild> CreateGuildAsync(string name, Account founder) =>
        (await (await _client.PostAsJsonAsync(Guilds, new { name, createdByAccountId = founder.Id })).ReadResultAsync<Guild>()).Result!;

    private async Task<Character> CreateCharacterAsync(Guild guild, string firstName, Account creator) =>
        (await (await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/characters", new { firstName, lastName = "Falk", createdByAccountId = creator.Id }))
            .ReadResultAsync<Character>()).Result!;

    private Task<HttpResponseMessage> AssignAsync(Guild guild, Character character, Account player) =>
        _client.PutAsJsonAsync($"{Guilds}/{guild.Id}/characters/{character.Id}/player", new { accountId = player.Id });

    [Fact]
    public async Task Create_MakesFounderAMember_OnBothSides()
    {
        var founder = await CreateAccountAsync("Ingrid");

        var response = await _client.PostAsJsonAsync(Guilds, new { name = "The Society of Upsala", createdByAccountId = founder.Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var guild = (await response.ReadResultAsync<Guild>()).Result!;
        Assert.True(ObjectCore.IsValidId<Guild>(guild.Id));
        Assert.Equal("The Society of Upsala", guild.Name);
        Assert.Equal(founder.Id, guild.CreatedBy);
        Assert.Equal(founder.Id, guild.GuildMasterAccountId);
        Assert.Equal([founder.Id], guild.MemberAccountIds);
        Assert.Equal([guild.Id], (await GetAccountAsync(founder.Id)).GuildIds);
    }

    [Fact]
    public async Task Create_WithTakenName_DifferentCase_IsConflict()
    {
        var founder = await CreateAccountAsync("Ingrid");
        await CreateGuildAsync("Lantern Watch", founder);

        var response = await _client.PostAsJsonAsync(Guilds, new { name = "LANTERN WATCH", createdByAccountId = founder.Id });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(GuildRepository.NameTaken, (await response.ReadResultAsync<Guild>()).ErrorCode);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("Bad<Name>")]
    public async Task Create_WithInvalidName_IsBadRequest(string name)
    {
        var founder = await CreateAccountAsync("Ingrid");

        var response = await _client.PostAsJsonAsync(Guilds, new { name, createdByAccountId = founder.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithUnknownFounder_IsNotFound()
    {
        var response = await _client.PostAsJsonAsync(Guilds, new { name = "Nobody's Guild", createdByAccountId = new Account().Id });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_ByNameAndByAccount()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var guild = await CreateGuildAsync("Lantern Watch", founder);

        var byName = (await (await _client.GetAsync($"{Guilds}/by-name/lantern%20watch")).ReadResultAsync<Guild>()).Result!;
        var byAccount = (await (await _client.GetAsync($"{Guilds}/by-account/{founder.Id}")).ReadResultAsync<List<Guild>>()).Result!;

        Assert.Equal(guild.Id, byName.Id);
        Assert.Equal(guild.Id, Assert.Single(byAccount).Id);
    }

    [Fact]
    public async Task AddMember_UpdatesGuildAndAccount_AndIsIdempotent()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var member = await CreateAccountAsync("Johan");
        var guild = await CreateGuildAsync("Lantern Watch", founder);

        var first = await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = member.Id });
        var again = await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = member.Id });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal([founder.Id, member.Id], (await GetGuildAsync(guild.Id)).MemberAccountIds);
        Assert.Equal([guild.Id], (await GetAccountAsync(member.Id)).GuildIds);
    }

    [Fact]
    public async Task CreateCharacter_BelongsToGuild_AndRequiresAMember()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var outsider = await CreateAccountAsync("Sigrid");
        var guild = await CreateGuildAsync("Lantern Watch", founder);

        var response = await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/characters", new { firstName = "Astrid", lastName = "Falk", createdByAccountId = founder.Id });
        var byOutsider = await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/characters", new { firstName = "Erik", lastName = "Lund", createdByAccountId = outsider.Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var character = (await response.ReadResultAsync<Character>()).Result!;
        Assert.True(ObjectCore.IsValidId<Character>(character.Id));
        Assert.Equal(guild.Id, character.GuildId);
        Assert.Equal([character.Id], (await GetGuildAsync(guild.Id)).CharacterIds);
        Assert.Equal(HttpStatusCode.BadRequest, byOutsider.StatusCode);
        Assert.Equal(GuildService.NotAMember, (await byOutsider.ReadResultAsync<Character>()).ErrorCode);

        var listed = (await (await _client.GetAsync($"{Guilds}/{guild.Id}/characters")).ReadResultAsync<List<Character>>()).Result!;
        Assert.Equal(character.Id, Assert.Single(listed).Id);
    }

    [Fact]
    public async Task CreateCharacter_WithTakenName_IsConflict()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var guild = await CreateGuildAsync("Lantern Watch", founder);
        await CreateCharacterAsync(guild, "Astrid", founder);

        var response = await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/characters", new { firstName = "astrid", lastName = "FALK", createdByAccountId = founder.Id });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(CharacterRepository.NameTaken, (await response.ReadResultAsync<Character>()).ErrorCode);
    }

    [Fact]
    public async Task AssignPlayer_RecordsWhoPlaysTheCharacter()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var guild = await CreateGuildAsync("Lantern Watch", founder);
        var character = await CreateCharacterAsync(guild, "Astrid", founder);

        var response = await AssignAsync(guild, character, founder);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.ReadResultAsync<Guild>()).Result!;
        Assert.Equal(founder.Id, updated.GetPlayerOf(character.Id));
        Assert.Equal(character.Id, updated.GetCharacterOf(founder.Id));
    }

    private async Task<(Account X, Account K, Guild Guild, Character Y, Character I)> CreateGuildWithTwoPlayersAsync()
    {
        var x = await CreateAccountAsync("PlayerX");
        var k = await CreateAccountAsync("PlayerK");
        var guild = await CreateGuildAsync("Lantern Watch", x);
        await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = k.Id });
        var y = await CreateCharacterAsync(guild, "Ylva", x);
        var i = await CreateCharacterAsync(guild, "Ivar", x);
        return (x, k, guild, y, i);
    }

    [Fact]
    public async Task AssignPlayer_SwitchingCharacter_FreesThePreviousOne()
    {
        var (x, k, guild, y, i) = await CreateGuildWithTwoPlayersAsync();

        await AssignAsync(guild, y, x);    // X plays Y.
        await AssignAsync(guild, i, x);    // Next time X plays I instead: Y becomes free.
        var final = (await (await AssignAsync(guild, y, k)).ReadResultAsync<Guild>()).Result!; // So K can play Y.

        Assert.Equal(k.Id, final.GetPlayerOf(y.Id));
        Assert.Equal(x.Id, final.GetPlayerOf(i.Id));
        Assert.Equal(2, final.CharacterAssignments.Count);
    }

    [Fact]
    public async Task AssignPlayer_WhileAnotherMemberPlaysIt_IsRefused()
    {
        var (x, k, guild, y, _) = await CreateGuildWithTwoPlayersAsync();
        await AssignAsync(guild, y, x);

        var response = await AssignAsync(guild, y, k);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var result = await response.ReadResultAsync<Guild>();
        Assert.Equal(GuildService.CharacterTaken, result.ErrorCode);
        Assert.Contains("PlayerX", result.ErrorMessage);
        Assert.Equal(x.Id, (await GetGuildAsync(guild.Id)).GetPlayerOf(y.Id));
    }

    [Fact]
    public async Task AssignPlayer_WhenAnotherPlayersClaimLandsFirst_IsMadeAgain()
    {
        // Two players press Play at the same moment: both read the guild, K's claim is saved first, and X's save
        // meets a newer version. X did nothing wrong and must not be turned away.
        var racing = await UseRacingStoreAsync();
        var (x, k, guild, y, i) = await CreateGuildWithTwoPlayersAsync();
        racing.BeforeNextSave = () => AssignAsync(guild, i, k);

        var response = await AssignAsync(guild, y, x);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var final = await GetGuildAsync(guild.Id);
        Assert.Equal(x.Id, final.GetPlayerOf(y.Id));
        Assert.Equal(k.Id, final.GetPlayerOf(i.Id));
    }

    [Fact]
    public async Task AssignPlayer_WhenAnotherPlayerTakesTheSameCharacterFirst_IsRefusedAsTaken()
    {
        var racing = await UseRacingStoreAsync();
        var (x, k, guild, y, _) = await CreateGuildWithTwoPlayersAsync();
        racing.BeforeNextSave = () => AssignAsync(guild, y, k);

        var response = await AssignAsync(guild, y, x);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(GuildService.CharacterTaken, (await response.ReadResultAsync<Guild>()).ErrorCode);
        Assert.Equal(k.Id, (await GetGuildAsync(guild.Id)).GetPlayerOf(y.Id));
    }

    // ---- Invitations, leaving, promoting, deleting -------------------------------------------------------------

    private Task<HttpResponseMessage> InviteAsync(Guild guild, string username, Account by) =>
        _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/invitations", new { username, invitedByAccountId = by.Id });

    private async Task<IReadOnlyList<AccountInvitation>> InvitationsOfAsync(Account account) =>
        (await (await _client.GetAsync($"{Guilds}/invitations/by-account/{account.Id}")).ReadResultAsync<List<AccountInvitation>>()).Result!;

    private async Task<GuildPeople> PeopleOfAsync(Guild guild) =>
        (await (await _client.GetAsync($"{Guilds}/{guild.Id}/people")).ReadResultAsync<GuildPeople>()).Result!;

    [Fact]
    public async Task Invite_ThenAccept_MakesTheAccountAMember()
    {
        var master = await CreateAccountAsync("Ingrid");
        var friend = await CreateAccountAsync("Karl");
        var guild = await CreateGuildAsync("Lantern Watch", master);

        var invited = await InviteAsync(guild, "KARL", master);

        Assert.Equal(HttpStatusCode.OK, invited.StatusCode);
        Assert.Empty((await GetAccountAsync(friend.Id)).GuildIds);
        var invitation = Assert.Single(await InvitationsOfAsync(friend));
        Assert.Equal(guild.Id, invitation.GuildId);
        Assert.Equal("Lantern Watch", invitation.GuildName);
        Assert.Equal("Ingrid", invitation.InvitedByUsername);
        var people = await PeopleOfAsync(guild);
        Assert.Equal(["Ingrid"], people.Members.Select(p => p.Username));
        Assert.True(people.Members[0].IsGuildMaster);
        Assert.Equal(["Karl"], people.Invited.Select(p => p.Username));

        var accepted = await _client.PostAsync($"{Guilds}/{guild.Id}/invitations/{friend.Id}/accept", null);

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal([master.Id, friend.Id], (await GetGuildAsync(guild.Id)).MemberAccountIds);
        Assert.Equal([guild.Id], (await GetAccountAsync(friend.Id)).GuildIds);
        Assert.Empty(await InvitationsOfAsync(friend));
        Assert.Empty((await PeopleOfAsync(guild)).Invited);
    }

    [Fact]
    public async Task Invite_Declined_LeavesNoTrace_AndCannotBeAcceptedAfterwards()
    {
        var master = await CreateAccountAsync("Ingrid");
        var friend = await CreateAccountAsync("Karl");
        var guild = await CreateGuildAsync("Lantern Watch", master);
        await InviteAsync(guild, "Karl", master);

        var declined = await _client.DeleteAsync($"{Guilds}/{guild.Id}/invitations/{friend.Id}");

        Assert.Equal(HttpStatusCode.OK, declined.StatusCode);
        Assert.Empty(await InvitationsOfAsync(friend));
        Assert.Empty((await GetGuildAsync(guild.Id)).Invitations);
        var accepted = await _client.PostAsync($"{Guilds}/{guild.Id}/invitations/{friend.Id}/accept", null);
        Assert.Equal(GuildService.NotInvited, (await accepted.ReadResultAsync<Guild>()).ErrorCode);
        Assert.Equal([master.Id], (await GetGuildAsync(guild.Id)).MemberAccountIds);
    }

    [Fact]
    public async Task Invite_IsTheGuildMastersToGive_AndNeedsAPlayerWhoIsNotAMember()
    {
        var master = await CreateAccountAsync("Ingrid");
        var member = await CreateAccountAsync("Karl");
        await CreateAccountAsync("Ylva");
        var guild = await CreateGuildAsync("Lantern Watch", master);
        await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = member.Id });

        Assert.Equal(HttpStatusCode.Forbidden, (await InviteAsync(guild, "Ylva", member)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await InviteAsync(guild, "Nobody", master)).StatusCode);
        Assert.Equal(GuildService.AlreadyAMember, (await (await InviteAsync(guild, "Karl", master)).ReadResultAsync<Guild>()).ErrorCode);

        // Inviting twice is one invitation.
        await InviteAsync(guild, "Ylva", master);
        await InviteAsync(guild, "Ylva", master);
        Assert.Single((await GetGuildAsync(guild.Id)).Invitations);
    }

    [Fact]
    public async Task Leave_RemovesTheMember_ButTheGuildMasterCannotLeave()
    {
        var master = await CreateAccountAsync("Ingrid");
        var member = await CreateAccountAsync("Karl");
        var guild = await CreateGuildAsync("Lantern Watch", master);
        await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = member.Id });

        var masterLeaves = await _client.DeleteAsync($"{Guilds}/{guild.Id}/members/{master.Id}");
        var memberLeaves = await _client.DeleteAsync($"{Guilds}/{guild.Id}/members/{member.Id}");

        Assert.Equal(GuildService.GuildMasterCannotLeave, (await masterLeaves.ReadResultAsync<Guild>()).ErrorCode);
        Assert.Equal(HttpStatusCode.OK, memberLeaves.StatusCode);
        Assert.Equal([master.Id], (await GetGuildAsync(guild.Id)).MemberAccountIds);
        Assert.Empty((await GetAccountAsync(member.Id)).GuildIds);
    }

    [Fact]
    public async Task Promote_HandsTheGuildOver_AndTheOldMasterMayThenLeave()
    {
        var master = await CreateAccountAsync("Ingrid");
        var member = await CreateAccountAsync("Karl");
        var outsider = await CreateAccountAsync("Ylva");
        var guild = await CreateGuildAsync("Lantern Watch", master);
        await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = member.Id });
        var url = $"{Guilds}/{guild.Id}/guild-master";

        Assert.Equal(HttpStatusCode.Forbidden, (await _client.PutAsJsonAsync(url, new { accountId = member.Id, byAccountId = member.Id })).StatusCode);
        Assert.Equal(GuildService.NotAMember, (await (await _client.PutAsJsonAsync(url, new { accountId = outsider.Id, byAccountId = master.Id })).ReadResultAsync<Guild>()).ErrorCode);

        var promoted = await _client.PutAsJsonAsync(url, new { accountId = member.Id, byAccountId = master.Id });

        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        Assert.Equal(member.Id, (await GetGuildAsync(guild.Id)).GuildMasterAccountId);
        Assert.Equal("Karl", (await PeopleOfAsync(guild)).Members[0].Username);
        Assert.Equal(HttpStatusCode.OK, (await _client.DeleteAsync($"{Guilds}/{guild.Id}/members/{master.Id}")).StatusCode);
        Assert.Equal(GuildService.GuildMasterCannotLeave, (await (await _client.DeleteAsync($"{Guilds}/{guild.Id}/members/{member.Id}")).ReadResultAsync<Guild>()).ErrorCode);
    }

    [Fact]
    public async Task Delete_ByTheGuildMaster_RemovesGuildCharactersMembershipsAndInvitations()
    {
        var master = await CreateAccountAsync("Ingrid");
        var member = await CreateAccountAsync("Karl");
        var invited = await CreateAccountAsync("Ylva");
        var guild = await CreateGuildAsync("Lantern Watch", master);
        await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = member.Id });
        await InviteAsync(guild, "Ylva", master);
        var character = await CreateCharacterAsync(guild, "Astrid", master);

        Assert.Equal(HttpStatusCode.Forbidden, (await _client.DeleteAsync($"{Guilds}/{guild.Id}?byAccountId={member.Id}")).StatusCode);

        var deleted = await _client.DeleteAsync($"{Guilds}/{guild.Id}?byAccountId={master.Id}");

        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Guilds}/{guild.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/characters/{character.Id}")).StatusCode);
        Assert.Empty((await GetAccountAsync(master.Id)).GuildIds);
        Assert.Empty((await GetAccountAsync(member.Id)).GuildIds);
        Assert.Empty(await InvitationsOfAsync(invited));

        // Both names are free again.
        var again = await CreateGuildAsync("Lantern Watch", master);
        Assert.Equal("Astrid Falk", (await CreateCharacterAsync(again, "Astrid", master)).Name);
    }

    [Fact]
    public async Task Delete_WhileAnotherMemberPlays_IsRefused()
    {
        var (x, _, guild, y, _) = await CreateGuildWithTwoPlayersAsync();
        var full = await GetGuildAsync(guild.Id);
        var master = full.GuildMasterAccountId;
        var other = full.MemberAccountIds.First(id => id != master);
        await _client.PutAsJsonAsync($"{Guilds}/{guild.Id}/characters/{y.Id}/player", new { accountId = other });

        var refused = await _client.DeleteAsync($"{Guilds}/{guild.Id}?byAccountId={master}");

        Assert.Equal(GuildService.GuildInPlay, (await refused.ReadResultAsync<Guild>()).ErrorCode);
        Assert.NotNull(await GetGuildAsync(guild.Id));
        _ = x;
    }

    /// <summary>Starts the API again with a guild store in which a save can be overtaken; the tests' client talks to it.</summary>
    private async Task<RacingGuildStore> UseRacingStoreAsync()
    {
        RacingGuildStore? racing = null;
        var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IGuildStore>(provider => racing = new RacingGuildStore((IGuildStore)provider.GetRequiredService<IAccountStore>()))));
        _client = factory.CreateClient();
        await _client.GetAsync($"{Guilds}/guild-00000000-0000-4000-8000-000000000000");    // Any request: the store is made on first use.
        return racing!;
    }

    [Fact]
    public async Task AssignPlayer_AfterTheClaimTimesOut_TakesTheCharacter()
    {
        var (x, k, guild, y, _) = await CreateGuildWithTwoPlayersAsync();
        await AssignAsync(guild, y, x);
        _factory.Clock.Advance(new GuildOptions().CharacterClaimTimeout + TimeSpan.FromSeconds(1));

        var response = await AssignAsync(guild, y, k);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var final = (await response.ReadResultAsync<Guild>()).Result!;
        Assert.Equal(k.Id, final.GetPlayerOf(y.Id));
        Assert.Single(final.CharacterAssignments);
    }

    [Fact]
    public async Task AssignPlayer_Again_RenewsTheClaim()
    {
        var (x, k, guild, y, _) = await CreateGuildWithTwoPlayersAsync();
        var timeout = new GuildOptions().CharacterClaimTimeout;
        await AssignAsync(guild, y, x);
        _factory.Clock.Advance(timeout - TimeSpan.FromMinutes(1));
        await AssignAsync(guild, y, x);    // Renewed just before it ran out.
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));

        var response = await AssignAsync(guild, y, k);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Roster_ShowsWhoPlaysEachCharacter()
    {
        var (x, _, guild, y, i) = await CreateGuildWithTwoPlayersAsync();
        await AssignAsync(guild, y, x);

        var response = await _client.GetAsync($"{Guilds}/{guild.Id}/roster");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var roster = (await response.ReadResultAsync<List<RosterEntry>>()).Result!;
        Assert.Equal([i.Id, y.Id], roster.Select(e => e.Character.Id));    // By name: Ivar, Ylva.
        Assert.Null(roster[0].PlayerAccountId);
        Assert.Equal(x.Id, roster[1].PlayerAccountId);
        Assert.Equal("PlayerX", roster[1].PlayerUsername);
        Assert.NotNull(roster[1].PlayingSince);
    }

    [Fact]
    public async Task Roster_ShowsTimedOutClaimsAsFree()
    {
        var (x, _, guild, y, _) = await CreateGuildWithTwoPlayersAsync();
        await AssignAsync(guild, y, x);
        _factory.Clock.Advance(new GuildOptions().CharacterClaimTimeout + TimeSpan.FromSeconds(1));

        var roster = (await (await _client.GetAsync($"{Guilds}/{guild.Id}/roster")).ReadResultAsync<List<RosterEntry>>()).Result!;

        Assert.All(roster, e => Assert.Null(e.PlayerAccountId));
    }

    [Fact]
    public async Task AssignPlayer_RequiresMemberAndGuildsCharacter()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var outsider = await CreateAccountAsync("Sigrid");
        var guild = await CreateGuildAsync("Lantern Watch", founder);
        var otherGuild = await CreateGuildAsync("Other Guild", outsider);
        var character = await CreateCharacterAsync(guild, "Astrid", founder);
        var otherCharacter = await CreateCharacterAsync(otherGuild, "Erik", outsider);

        var byOutsider = await AssignAsync(guild, character, outsider);
        var wrongGuild = await AssignAsync(guild, otherCharacter, founder);

        Assert.Equal(GuildService.NotAMember, (await byOutsider.ReadResultAsync<Guild>()).ErrorCode);
        Assert.Equal(GuildService.CharacterNotInGuild, (await wrongGuild.ReadResultAsync<Guild>()).ErrorCode);
    }

    [Fact]
    public async Task ReleasePlayer_FreesTheCharacter()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var guild = await CreateGuildAsync("Lantern Watch", founder);
        var character = await CreateCharacterAsync(guild, "Astrid", founder);
        await AssignAsync(guild, character, founder);

        var response = await _client.DeleteAsync($"{Guilds}/{guild.Id}/characters/{character.Id}/player");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await GetGuildAsync(guild.Id)).CharacterAssignments);
    }

    [Fact]
    public async Task RemoveMember_UpdatesBothSides_AndFreesTheirCharacter()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var member = await CreateAccountAsync("Johan");
        var guild = await CreateGuildAsync("Lantern Watch", founder);
        await _client.PostAsJsonAsync($"{Guilds}/{guild.Id}/members", new { accountId = member.Id });
        var character = await CreateCharacterAsync(guild, "Astrid", founder);
        await AssignAsync(guild, character, member);

        var response = await _client.DeleteAsync($"{Guilds}/{guild.Id}/members/{member.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await GetGuildAsync(guild.Id);
        Assert.Equal([founder.Id], updated.MemberAccountIds);
        Assert.Null(updated.GetPlayerOf(character.Id));
        Assert.Empty((await GetAccountAsync(member.Id)).GuildIds);
        Assert.Equal([character.Id], updated.CharacterIds); // The character stays with the guild.
    }

    [Fact]
    public async Task RemoveMember_GuildMaster_IsRefused()
    {
        var founder = await CreateAccountAsync("Ingrid");
        var guild = await CreateGuildAsync("Lantern Watch", founder);

        var response = await _client.DeleteAsync($"{Guilds}/{guild.Id}/members/{founder.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(GuildService.GuildMasterCannotLeave, (await response.ReadResultAsync<Guild>()).ErrorCode);
        Assert.Equal([founder.Id], (await GetGuildAsync(guild.Id)).MemberAccountIds);
    }

    [Fact]
    public async Task Get_UnknownOrMalformedId()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Guilds}/{new Guild().Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{Guilds}/account-{Guid.NewGuid()}")).StatusCode);
    }
}
