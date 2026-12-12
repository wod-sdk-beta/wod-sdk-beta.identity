using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>The sign-in log records the client and the contact each attempt carries, never one left over from another attempt.</summary>
public sealed class SignInLogServiceTests
{
    [Fact]
    public async Task RecordAsync_ShouldWriteTheAttemptsClientAndContact()
    {
        var repository = new CapturingRepository();
        var contact = Guid.NewGuid();

        await Service(repository).RecordAsync(Attempt(clientId: "app-a", contact: contact));
        await Service(repository).RecordAsync(Attempt());

        repository.Entries.Select(entry => (entry.ClientId, entry.TrustedContactUserId)).Should().Equal(("app-a", contact), (null, null));
    }

    [Fact]
    public async Task RecordAsync_ShouldKeepTheFirst100CharactersOfTheClient()
    {
        var repository = new CapturingRepository();

        await Service(repository).RecordAsync(Attempt(clientId: new string('c', 150)));
        await Service(repository).RecordAsync(Attempt(clientId: "   "));

        repository.Entries[0].ClientId.Should().Be(new string('c', 100));
        repository.Entries[1].ClientId.Should().BeNull("a blank client names nothing");
    }

    private static SignInLogService Service(ISignInLogRepository repository)
        => new(repository, new SignInLogOptions(), new FakeTimeProvider(), NullLogger<SignInLogService>.Instance);

    private static SignInAttempt Attempt(string? clientId = null, Guid? contact = null) => new()
    {
        Method = SignInMethodConstants.Password,
        Result = SignInResultConstants.Succeeded,
        ClientId = clientId,
        TrustedContactUserId = contact,
    };

    private sealed class CapturingRepository : ISignInLogRepository
    {
        public List<IdentitySignInLogEntryEntity> Entries { get; } = [];

        public Task<long> AddAsync(IdentitySignInLogEntryEntity entry, CancellationToken cancellationToken = default)
        {
            Entries.Add(entry);
            return Task.FromResult((long)Entries.Count);
        }

        public Task SetSessionAsync(long entryId, Guid sessionId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<IdentitySignInLogEntryEntity>> ListForUserAsync(Guid userId, int take, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<IdentitySignInLogEntryEntity>>(Entries);

        public Task<int> DeleteBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }
}
