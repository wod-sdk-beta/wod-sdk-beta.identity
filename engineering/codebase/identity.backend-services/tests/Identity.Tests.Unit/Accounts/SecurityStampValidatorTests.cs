using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.SecurityStamps;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The validator caches the stored stamp for the interval, yet a stamp the cache does not know is judged against a fresh
/// read, so a rotation another code path made (two-factor, a passkey) never refuses the cookie issued after it.
/// </summary>
public sealed class SecurityStampValidatorTests : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly StampRepository _repository = new();
    private readonly SecurityStampValidator _validator;

    public SecurityStampValidatorTests()
        => _validator = new SecurityStampValidator(_repository, new IdentityCoreOptions(), new SecurityStampValidationOptions(), _cache, NullLogger<SecurityStampValidator>.Instance);

    public void Dispose() => _cache.Dispose();

    [Fact]
    public async Task ValidateAsync_ShouldAcceptTheStoredStampAndCacheIt_WhenTheCacheHoldsAnOlderOne()
    {
        await CacheAsync("A");
        _repository.Stamp = "B";

        (await _validator.ValidateAsync(Principal("B"))).Should().BeTrue("the stored stamp rotated and the cookie carries the new one");
        _repository.Reads.Should().Be(2, "the cache missed once and the stored stamp was read again");

        _repository.Stamp = "C";
        (await _validator.ValidateAsync(Principal("B"))).Should().BeTrue("the refreshed cache now holds B");
        _repository.Reads.Should().Be(2, "a stamp the cache holds is not read again");
    }

    [Fact]
    public async Task ValidateAsync_ShouldAcceptAStampTheCacheHolds_WithinTheIntervalWithoutReadingTheStore()
    {
        await CacheAsync("A");
        _repository.Stamp = "B";

        (await _validator.ValidateAsync(Principal("A"))).Should().BeTrue("a rotation reaches a host once its cache expires or forgets");
        _repository.Reads.Should().Be(1, "the cache answered");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectAStampThatMatchesNeitherTheCacheNorTheStore()
    {
        await CacheAsync("A");
        _repository.Stamp = "B";

        (await _validator.ValidateAsync(Principal("C"))).Should().BeFalse();
        _repository.Reads.Should().Be(2, "the stored stamp is read once to judge it");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectAnOldStamp_OnceTheCacheIsForgotten()
    {
        await CacheAsync("A");
        _repository.Stamp = "B";
        _validator.Forget(_repository.UserId);

        (await _validator.ValidateAsync(Principal("A"))).Should().BeFalse("the stored stamp rotated away from the cookie's");
        (await _validator.ValidateAsync(Principal("B"))).Should().BeTrue();
        _repository.Reads.Should().Be(2, "the first read after the forget refreshed the cache");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectAPrincipal_WhenTheUserIsGone()
    {
        await CacheAsync("A");
        _repository.Stamp = null;

        (await _validator.ValidateAsync(Principal("B"))).Should().BeFalse();
        (await _validator.ValidateAsync(Principal("A"))).Should().BeFalse("a gone user leaves no cached stamp to match");
    }

    private async Task CacheAsync(string stamp)
    {
        _repository.Stamp = stamp;
        (await _validator.ValidateAsync(Principal(stamp))).Should().BeTrue();
        _repository.Reads.Should().Be(1);
    }

    private ClaimsPrincipal Principal(string stamp) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, _repository.UserId.ToString()), new Claim("AspNet.Identity.SecurityStamp", stamp)], "Cookies"));

    private sealed class StampRepository : IUserRepository
    {
        public Guid UserId { get; } = Guid.NewGuid();

        public string? Stamp { get; set; }

        public int Reads { get; private set; }

        public Task<IdentityUserEntity?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(userId == UserId && Stamp is not null ? new IdentityUserEntity { Id = UserId, SecurityStamp = Stamp } : null);
        }

        public Task CreateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpdateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IdentityUserEntity?> FindByNormalizedUserNameAsync(string normalizedUserName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IdentityUserEntity?> FindByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IdentityUserEntity?> FindByConfirmedPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> CountFailedAttemptAsync(IdentityUserEntity user, int maxFailedAttempts, DateTimeOffset lockoutEnd, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ResetFailedAttemptsAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
