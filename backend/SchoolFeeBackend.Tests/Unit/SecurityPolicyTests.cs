using SchoolFeeBackend.Application.Services;

namespace SchoolFeeBackend.Tests.Unit;

public class SecurityPolicyTests
{
    [Theory]
    [InlineData("Valid#Pass1")]
    [InlineData("Abcdefg1")]
    public void Strong_passwords_pass_the_policy(string password) => Assert.Null(PasswordService.GetStrengthError(password));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Abcde1")]
    [InlineData("abcdefg1")]
    [InlineData("ABCDEFG1")]
    [InlineData("Abcdefgh")]
    public void Weak_passwords_are_rejected(string? password) => Assert.NotNull(PasswordService.GetStrengthError(password));

    [Fact]
    public void Overlong_passwords_are_rejected() => Assert.NotNull(PasswordService.GetStrengthError("Aa1" + new string('x', 98)));

    [Fact]
    public void Failure_counter_blocks_only_after_the_limit_and_does_not_count_checks()
    {
        var service = new RateLimitService();
        var key = $"unit-ip:{Guid.NewGuid():N}";

        // Checking never consumes budget.
        for (var i = 0; i < 20; i++) Assert.False(service.IsBlocked(key, 3));

        service.RegisterFailure(key);
        service.RegisterFailure(key);
        Assert.False(service.IsBlocked(key, 3));
        service.RegisterFailure(key);
        Assert.True(service.IsBlocked(key, 3));
        Assert.False(service.IsBlocked($"unit-ip:{Guid.NewGuid():N}", 3));
    }

    [Fact]
    public void Custom_request_limit_is_respected()
    {
        var service = new RateLimitService();
        var key = $"unit-limit:{Guid.NewGuid():N}";
        for (var i = 0; i < 3; i++) Assert.True(service.IsAllowed(key, 3));
        Assert.False(service.IsAllowed(key, 3));
    }
}
