using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Tests.Unit;

public class RateLimitServiceTests
{
    // Buckets are static (process-wide), so every test uses its own keys.
    private static string UniqueKey() => $"unit-test:{Guid.NewGuid():N}";

    [Fact]
    public void Allows_ten_requests_per_key_then_blocks()
    {
        var service = new RateLimitService();
        var key = UniqueKey();

        for (var i = 1; i <= 10; i++)
        {
            Assert.True(service.IsAllowed(key), $"request {i} should be allowed");
        }

        Assert.False(service.IsAllowed(key));
        Assert.False(service.IsAllowed(key));
    }

    [Fact]
    public void Keys_are_independent()
    {
        var service = new RateLimitService();
        var blocked = UniqueKey();
        for (var i = 0; i < 11; i++) service.IsAllowed(blocked);

        Assert.False(service.IsAllowed(blocked));
        Assert.True(service.IsAllowed(UniqueKey()));
    }

    [Fact]
    public void Window_is_shared_across_instances()
    {
        // Registered as a singleton, but the buckets are static: a new instance must not reset a client's window.
        var key = UniqueKey();
        for (var i = 0; i < 10; i++) Assert.True(new RateLimitService().IsAllowed(key));

        Assert.False(new RateLimitService().IsAllowed(key));
    }

    [Fact]
    public void Concurrent_requests_never_exceed_the_limit()
    {
        var service = new RateLimitService();
        var key = UniqueKey();
        var allowed = 0;

        Parallel.For(0, 200, _ =>
        {
            if (service.IsAllowed(key)) Interlocked.Increment(ref allowed);
        });

        Assert.Equal(10, allowed);
    }
}

public class PasswordServiceTests
{
    private readonly PasswordService _service = new();

    [Fact]
    public void Hash_is_salted_bcrypt_and_verifies()
    {
        var first = _service.HashPassword("Correct#Horse1");
        var second = _service.HashPassword("Correct#Horse1");

        Assert.StartsWith("$2", first);
        Assert.DoesNotContain("Correct#Horse1", first);
        Assert.NotEqual(first, second);
        Assert.True(_service.VerifyPassword("Correct#Horse1", first));
        Assert.True(_service.VerifyPassword("Correct#Horse1", second));
    }

    [Fact]
    public void Wrong_password_fails()
    {
        var hash = _service.HashPassword("Correct#Horse1");
        Assert.False(_service.VerifyPassword("correct#horse1", hash));
        Assert.False(_service.VerifyPassword("", hash));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("plaintext-not-a-hash")]
    [InlineData("$2a$12$tooshort")]
    public void Missing_or_malformed_hash_fails_without_throwing(string? storedHash)
        => Assert.False(_service.VerifyPassword("anything", storedHash));

    [Fact]
    public void Submitting_the_hash_itself_does_not_verify()
    {
        var hash = _service.HashPassword("Correct#Horse1");
        Assert.False(_service.VerifyPassword(hash, hash));
    }
}

public class ExceptionMessageMapperTests
{
    private const string Generic = "The operation could not be completed. Please review the submitted data and try again.";

    [Fact]
    public async Task Application_business_rule_message_is_returned_verbatim()
    {
        // PaymentService validates the amount before touching the database, so no DbContext is needed.
        var service = new PaymentService(null!);
        var exception = await Assert.ThrowsAsync<ValidationException>(
            () => service.CreatePaymentAsync(new PaymentCreateRequest("stu-1", 0, 0, "Cash", null, "staff"), null));

        Assert.Equal("Amount received must be greater than zero.", ExceptionMessageMapper.ToUserMessage(exception));
    }

    [Fact]
    public void Framework_invalid_operation_message_is_not_leaked()
    {
        // Thrown outside the application assembly (e.g. by EF Core/LINQ): may contain entity names, keys or SQL.
        var exception = Throw(() => new[] { 1, 2 }.Single());
        var message = ExceptionMessageMapper.ToUserMessage(exception);

        Assert.Equal(Generic, message);
        Assert.DoesNotContain(exception.Message, message);
    }

    [Fact]
    public void Framework_exception_with_sql_details_is_not_leaked()
    {
        var exception = Throw(() => throw new InvalidOperationException("SELECT password FROM \"AppUsers\" WHERE \"Id\" = 'secret-id'"));
        var message = ExceptionMessageMapper.ToUserMessage(exception);

        Assert.DoesNotContain("password", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-id", message);
    }

    [Fact]
    public void Unique_violation_is_mapped_to_friendly_message()
    {
        var exception = new DbUpdateException("An error occurred while saving the entity changes.",
            new Exception("23505: duplicate key value violates unique constraint \"IX_AppUsers_Username\""));

        var message = ExceptionMessageMapper.ToUserMessage(exception);

        Assert.Equal("This record already exists. Please use different values.", message);
        Assert.DoesNotContain("IX_AppUsers_Username", message);
    }

    [Fact]
    public void Foreign_key_violation_is_mapped_to_friendly_message()
    {
        var exception = new DbUpdateException("save failed", new Exception("23503: insert or update on table \"PaymentAllocations\" violates foreign key constraint"));
        Assert.Equal("The selected related record is invalid or no longer available.", ExceptionMessageMapper.ToUserMessage(exception));
    }

    [Fact]
    public void Other_db_update_failures_get_a_generic_conflict_message()
    {
        var exception = new DbUpdateException("save failed", new Exception("40001: could not serialize access"));
        var message = ExceptionMessageMapper.ToUserMessage(exception);

        Assert.StartsWith("The record could not be saved", message);
        Assert.DoesNotContain("40001", message);
    }

    [Fact]
    public void Unknown_exception_gets_generic_message()
    {
        var exception = new NullReferenceException("Object reference not set to an instance of an object at SchoolFeeBackend.Secret");
        Assert.Equal(Generic, ExceptionMessageMapper.ToUserMessage(exception));
    }

    private static Exception Throw(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            return exception;
        }

        throw new InvalidOperationException("Expected the action to throw.");
    }
}
