using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

/// <summary>
/// One published version of one agreement for playing the game. Never changed once published: a new text is a new
/// version, and everyone it is for must accept that one before they play again.
/// Id: "playterms-{guid}". Stored by <see cref="Repositorys.PlayTermsRepository"/>.
/// </summary>
public sealed class PlayTerms : BaseCore
{
    /// <summary>For everyone who plays. Covers the whole game, with every update so far.</summary>
    public const string Game = "game";

    /// <summary>For everyone who has a mystery: one agreement for all mysteries, however many they have.</summary>
    public const string Mysteries = "mysteries";

    /// <summary>For subscribers, for as long as the subscription runs.</summary>
    public const string Subscription = "subscription";

    /// <summary>
    /// Which agreement this is, and so who it is for: <see cref="Game"/>, <see cref="Mysteries"/>,
    /// <see cref="Subscription"/>, or the store id of one product ("vaesen-thursday-wolf") with rules of its own,
    /// for those who own it.
    /// </summary>
    [JsonProperty("key")]
    public string Key { get; set; } = "";

    /// <summary>1, 2, 3... within the agreement. Only the highest is in force.</summary>
    [JsonProperty("number")]
    public int Number { get; set; }

    [JsonProperty("title")]
    public string Title { get; set; } = "";

    /// <summary>Plain text, with empty lines between paragraphs.</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";
}

/// <summary>
/// That an account accepted a version of an agreement; <see cref="BaseCore.CreatedAt"/> says when. Never changed or
/// removed. Its id is made from the account and the version, so accepting twice leaves one.
/// </summary>
public sealed class PlayTermsAcceptance : BaseCore
{
    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    /// <summary>The <see cref="PlayTerms"/> accepted: the exact text.</summary>
    [JsonProperty("termsId")]
    public string TermsId { get; set; } = "";

    [JsonProperty("key")]
    public string Key { get; set; } = "";

    [JsonProperty("number")]
    public int Number { get; set; }

    public static PlayTermsAcceptance Of(string accountId, PlayTerms terms) => new()
    {
        Id = IdFor(accountId, terms.Id),
        AccountId = accountId,
        TermsId = terms.Id,
        Key = terms.Key,
        Number = terms.Number,
        CreatedBy = accountId,
    };

    public static string IdFor(string accountId, string termsId) => FormatId(
        GetDefaultPrefix<PlayTermsAcceptance>(),
        new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{accountId}#{termsId}")).AsSpan(0, 16)));
}

/// <summary>A version of an agreement as it is shown.</summary>
public sealed class PlayTermsView
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("key")]
    public string Key { get; set; } = "";

    [JsonProperty("number")]
    public int Number { get; set; }

    [JsonProperty("title")]
    public string Title { get; set; } = "";

    [JsonProperty("text")]
    public string Text { get; set; } = "";

    [JsonProperty("publishedAt")]
    public DateTime PublishedAt { get; set; }

    /// <summary>The player accepted an earlier version: this is a change, not something new to them.</summary>
    [JsonProperty("isUpdate")]
    public bool IsUpdate { get; set; }

    public static PlayTermsView Of(PlayTerms terms, bool isUpdate = false) => new()
    {
        Id = terms.Id,
        Key = terms.Key,
        Number = terms.Number,
        Title = terms.Title,
        Text = terms.Text,
        PublishedAt = terms.CreatedAt,
        IsUpdate = isUpdate,
    };
}

public sealed class AcceptPlayTermsRequest
{
    /// <summary>The ids of the agreements the player was shown.</summary>
    [JsonProperty("termsIds")]
    public List<string> TermsIds { get; set; } = [];
}

public sealed class PublishPlayTermsRequest
{
    /// <summary>"game", "mysteries", "subscription" or a product's store id.</summary>
    [JsonProperty("key")]
    public string Key { get; set; } = "";

    [JsonProperty("title")]
    public string Title { get; set; } = "";

    [JsonProperty("text")]
    public string Text { get; set; } = "";
}

/// <summary>What an account has accepted, and what it still has to.</summary>
public sealed class AccountPlayTerms
{
    [JsonProperty("accepted")]
    public IReadOnlyList<PlayTermsAcceptance> Accepted { get; set; } = [];

    [JsonProperty("pending")]
    public IReadOnlyList<PlayTermsView> Pending { get; set; } = [];
}
