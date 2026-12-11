using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

public enum GiftState
{
    /// <summary>A code nobody has used.</summary>
    Unused,

    /// <summary>A code that gave someone the product.</summary>
    Used,

    /// <summary>It went straight to a friend: there never was a code.</summary>
    Given,

    /// <summary>The buyer got their money back before the code was used: it gives nothing any more.</summary>
    Refunded,
}

/// <summary>
/// A product that is paid for (or given away by us) and is to be someone else's. Id: "gift-{guid}", for a bought one
/// made from its purchase, so a payment that is recorded twice gives one gift. People are in it by account id only.
/// Stored by <see cref="Repositorys.GiftRepository"/>.
/// </summary>
public sealed class Gift : BaseCore
{
    [JsonProperty("productId")]
    public string ProductId { get; set; } = "";

    [JsonProperty("productName")]
    public string ProductName { get; set; } = "";

    /// <summary>As <see cref="GiftCodes.Normalize"/> gives it. Null when it went straight to a friend.</summary>
    [JsonProperty("code")]
    public string? Code { get; set; }

    [JsonProperty("state")]
    [JsonConverter(typeof(StringEnumConverter))]
    public GiftState State { get; set; }

    /// <summary>Who paid. Null for a code from us.</summary>
    [JsonProperty("boughtBy")]
    public string? BoughtBy { get; set; }

    [JsonProperty("purchaseId")]
    public string? PurchaseId { get; set; }

    /// <summary>For a code from us: what it was made for, e.g. "testers-2027-01".</summary>
    [JsonProperty("campaign")]
    public string? Campaign { get; set; }

    /// <summary>Whose the product became.</summary>
    [JsonProperty("receivedBy")]
    public string? ReceivedBy { get; set; }

    [JsonProperty("receivedAt")]
    public DateTime? ReceivedAt { get; set; }
}

/// <summary>
/// The codes on gifts: sixteen characters, eighty random bits, shown in fours. The letters that look like digits
/// (I, L, O) and U are not in them, and are read as the digits they look like.
/// </summary>
public static class GiftCodes
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 16;

    public static string Create() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>What was typed, without spaces and dashes. Null when it cannot be a code.</summary>
    public static string? Normalize(string? typed)
    {
        if (typed is null || typed.Length > 64)
        {
            return null;
        }

        var code = new string(typed.Where(c => !char.IsWhiteSpace(c) && c != '-').Select(c => char.ToUpperInvariant(c) switch
        {
            'O' => '0',
            'I' or 'L' => '1',
            var other => other,
        }).ToArray());
        return code.Length == Length && code.All(Alphabet.Contains) ? code : null;
    }

    /// <summary>"0123-4567-89AB-CDEF".</summary>
    public static string Show(string code) => string.Join('-', code.Chunk(4).Select(part => new string(part)));
}

/// <summary>A gift as its buyer sees it.</summary>
public sealed class GiftView
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("productId")]
    public string ProductId { get; set; } = "";

    [JsonProperty("productName")]
    public string ProductName { get; set; } = "";

    [JsonProperty("code")]
    public string? Code { get; set; }

    /// <summary>The NorseID of the friend it went to.</summary>
    [JsonProperty("to")]
    public string? To { get; set; }

    [JsonProperty("state")]
    [JsonConverter(typeof(StringEnumConverter))]
    public GiftState State { get; set; }

    [JsonProperty("bought")]
    public DateTime Bought { get; set; }

    /// <summary>The NorseID of whoever used the code.</summary>
    [JsonProperty("usedBy")]
    public string? UsedBy { get; set; }
}

public sealed class GiftCheckoutRequest
{
    [JsonProperty("productId")]
    public string? ProductId { get; set; }

    /// <summary>The version of the terms of purchase the buyer accepted.</summary>
    [JsonProperty("termsVersion")]
    public string? TermsVersion { get; set; }

    /// <summary>The same, by the name <see cref="StartCheckoutRequest"/> has for it.</summary>
    [JsonProperty("acceptedTerms")]
    public string? AcceptedTerms { get; set; }

    /// <summary>The friend it is for. Null: the buyer gets a code.</summary>
    [JsonProperty("friendAccountId")]
    public string? FriendAccountId { get; set; }
}

public sealed class RedeemCodeRequest
{
    [JsonProperty("code")]
    public string? Code { get; set; }
}

public sealed class RedeemedView
{
    [JsonProperty("productId")]
    public string ProductId { get; set; } = "";

    [JsonProperty("productName")]
    public string ProductName { get; set; } = "";
}

/// <summary>Back office: codes to hand out.</summary>
public sealed class MakeGiftCodesRequest
{
    public const int MaxCount = 200;

    [JsonProperty("productId")]
    public string? ProductId { get; set; }

    [JsonProperty("count")]
    public int Count { get; set; } = 1;

    /// <summary>What they are for: 3 to 40 lowercase letters, digits and dashes.</summary>
    [JsonProperty("campaign")]
    public string? Campaign { get; set; }
}

public sealed class GiftCampaignView
{
    [JsonProperty("campaign")]
    public string Campaign { get; set; } = "";

    [JsonProperty("gifts")]
    public List<GiftView> Gifts { get; set; } = [];
}
