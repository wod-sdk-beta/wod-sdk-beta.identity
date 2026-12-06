using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using WoW.Two.Sdk.Beta.Be.Identity.Core;
using WoW.Two.Sdk.Beta.Be.Identity.Otp;

namespace WoW.Two.Sdk.Beta.Be.Identity.Telegram;

/// <summary>
/// Provides the bot's phone links: the chat a number is linked to, and start links that link one. A start link is
/// <c>https://t.me/{bot}?start={token}</c> with 32 random characters; only the token's SHA-256 is stored, and making one
/// is rate-limited per number by <see cref="OtpOptions.RateLimitWindow"/> and per origin by <see cref="OtpOptions.OriginRateLimitWindow"/>.
/// </summary>
/// <param name="repository">The links and start links.</param>
/// <param name="hasher">Keys the origin as the OTP store does.</param>
/// <param name="otp">The window between two requests.</param>
/// <param name="options">The bot; <c>Identity:Telegram</c> reloads live.</param>
/// <param name="time">The clock expiry and windows are measured against.</param>
public sealed class TelegramLinkService(
    ITelegramLinkRepository repository,
    OtpCodeHasher hasher,
    OtpOptions otp,
    IOptionsMonitor<TelegramBotOptions> options,
    TimeProvider time)
{
    private const int TokenBytes = 24;

    /// <summary>Whether the bot runs.</summary>
    public bool IsEnabled => options.CurrentValue.IsEnabled;

    /// <summary>How long a start link works (<c>Identity:Telegram:LinkLifetime</c>).</summary>
    public TimeSpan LinkLifetime => options.CurrentValue.LinkLifetime;

    /// <summary>The chat <paramref name="phoneNumber"/> is linked to on the current bot, or null.</summary>
    /// <param name="phoneNumber">The number in E.164.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    public async Task<long?> FindChatAsync(string phoneNumber, CancellationToken cancellationToken = default)
        => (await repository.FindLinkAsync(options.CurrentValue.NormalizedBotUserName, phoneNumber, cancellationToken))?.ChatId;

    /// <summary>
    /// Whether a start link was made for <paramref name="phoneNumber"/> within <see cref="OtpOptions.RateLimitWindow"/>, or
    /// from <paramref name="origin"/> within the shorter <see cref="OtpOptions.OriginRateLimitWindow"/>.
    /// </summary>
    /// <param name="phoneNumber">The number in E.164; null checks the origin only, as for a link the contact names the number of.</param>
    /// <param name="origin">Where the request came from; null checks the number only.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    public async Task<bool> IsRateLimitedAsync(string? phoneNumber, string? origin, CancellationToken cancellationToken = default)
    {
        var bot = options.CurrentValue.NormalizedBotUserName;
        var now = time.GetUtcNow();
        return (phoneNumber is not null && await repository.HasRecentRequestAsync(bot, phoneNumber, null, now - otp.RateLimitWindow, cancellationToken))
            || (OriginHashOf(origin) is { } originHash
                && await repository.HasRecentRequestAsync(bot, phoneNumber, originHash, now - otp.OriginRateLimitWindow, cancellationToken));
    }

    /// <summary>Makes a start link for <paramref name="phoneNumber"/>; the shared contact must hold that number.</summary>
    /// <param name="phoneNumber">The number in E.164.</param>
    /// <param name="purpose">What completing it leads to, one of <see cref="TelegramLinkPurposeConstants"/>.</param>
    /// <param name="origin">Where the request came from, for rate limiting; null when unknown.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The <c>t.me</c> URL to open.</returns>
    public Task<string> CreateStartLinkAsync(string phoneNumber, string purpose, string? origin, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phoneNumber);
        return CreateStartLinkAsync(phoneNumber, purpose, referenceId: null, origin, cancellationToken);
    }

    /// <summary>
    /// Makes a start link for <paramref name="purpose"/> carrying <paramref name="referenceId"/>; the shared contact must hold
    /// <paramref name="phoneNumber"/>, or, when it is null, names the number itself.
    /// </summary>
    /// <param name="phoneNumber">The number in E.164, or null for the contact to name it.</param>
    /// <param name="purpose">What completing it leads to, one of <see cref="TelegramLinkPurposeConstants"/>.</param>
    /// <param name="referenceId">The record the purpose completes, such as an invitation sign-up; null for none.</param>
    /// <param name="origin">Where the request came from, for rate limiting; null when unknown.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The <c>t.me</c> URL to open.</returns>
    public async Task<string> CreateStartLinkAsync(string? phoneNumber, string purpose, Guid? referenceId, string? origin, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);

        var current = options.CurrentValue;
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
        var now = time.GetUtcNow();
        await repository.AddRequestAsync(
            new IdentityTelegramLinkRequestEntity
            {
                Id = Guid.CreateVersion7(now),
                TokenHash = TokenHashOf(token),
                Purpose = purpose,
                BotUserName = current.NormalizedBotUserName,
                PhoneNumber = phoneNumber,
                ReferenceId = referenceId,
                OriginHash = OriginHashOf(origin),
                CreatedAt = now,
                ExpiresAt = now + current.LinkLifetime,
            },
            cancellationToken);

        return string.Create(CultureInfo.InvariantCulture, $"https://t.me/{current.BotUserName!.Trim().TrimStart('@')}?start={token}");
    }

    /// <summary>The hex SHA-256 a start token is stored and looked up by.</summary>
    /// <param name="token">The token from the link.</param>
    internal static string TokenHashOf(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private string? OriginHashOf(string? origin) => string.IsNullOrWhiteSpace(origin) ? null : hasher.Origin(origin);
}
