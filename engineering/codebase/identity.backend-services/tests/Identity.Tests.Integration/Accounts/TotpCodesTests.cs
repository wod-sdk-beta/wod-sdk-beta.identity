using AwesomeAssertions;
using OtpNet;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The test helper must hand out codes the server accepts when a 30-second step ends between making the code and checking
/// it: the helper once built a code for the step before the current one, which left the window at a boundary and failed
/// one run in a hundred.
/// </summary>
public sealed class TotpCodesTests
{
    private static readonly VerificationWindow Window = new(previous: 1, future: 1);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void At_ShouldVerify_WhenTheServerChecksUpToAStepAfterTheCodeWasMade(int steps)
    {
        var key = KeyGeneration.GenerateRandomKey(20);
        var start = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

        for (var second = 0; second < 30; second++)
        {
            for (var delay = 0; delay <= 30; delay++)
            {
                var madeAt = start.AddSeconds(second);
                var code = TotpCodes.At(key, steps, madeAt);

                new Totp(key).VerifyTotp(madeAt.AddSeconds(delay), code, out _, Window)
                    .Should().BeTrue($"a code made {second}s into a step must verify {delay}s later");
            }
        }
    }

    [Fact]
    public void At_ShouldRefuseAPastStep_BecauseAStepBoundaryTakesItOutOfTheWindow()
    {
        var key = KeyGeneration.GenerateRandomKey(20);

        var past = () => TotpCodes.At(key, -1);
        var far = () => TotpCodes.At(key, 2);

        past.Should().Throw<ArgumentOutOfRangeException>();
        far.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void At_ShouldGiveTwoCodesOnDifferentSteps_SoOneVerifiesAfterTheOtherWasSpent()
    {
        var key = KeyGeneration.GenerateRandomKey(20);
        var now = new DateTime(2026, 12, 12, 10, 0, 15, DateTimeKind.Utc);

        new Totp(key).VerifyTotp(now, TotpCodes.At(key, 0, now), out var first, Window).Should().BeTrue();
        new Totp(key).VerifyTotp(now, TotpCodes.At(key, 1, now), out var second, Window).Should().BeTrue();

        second.Should().BeGreaterThan(first, "the replay rule refuses a step at or before the last accepted one");
    }
}
