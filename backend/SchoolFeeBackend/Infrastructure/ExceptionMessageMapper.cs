using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace SchoolFeeBackend.Infrastructure;

public static class ExceptionMessageMapper
{
    public static string ToUserMessage(Exception exception)
    {
        if (exception is null)
        {
            return "The operation could not be completed. Please review the submitted data and try again.";
        }

        // Business-rule messages raised by this application are written for end users and are returned as-is.
        // Framework/library exceptions (EF Core, Npgsql, LINQ, ...) can contain internal details (entity names,
        // key values, SQL) and are never echoed back verbatim.
        if ((exception is ValidationException || exception is InvalidOperationException)
            && IsThrownByApplication(exception)
            && !string.IsNullOrWhiteSpace(exception.Message))
        {
            return exception.Message;
        }

        var combinedMessage = BuildCombinedMessage(exception);

        if (combinedMessage.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("unique", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("already exists", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("23505", StringComparison.OrdinalIgnoreCase))
        {
            return "This record already exists. Please use different values.";
        }

        if (combinedMessage.Contains("foreign key", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("23503", StringComparison.OrdinalIgnoreCase))
        {
            return "The selected related record is invalid or no longer available.";
        }

        if (combinedMessage.Contains("not null", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("null value", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("required", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("23502", StringComparison.OrdinalIgnoreCase))
        {
            return "A required value is missing. Please review the form and try again.";
        }

        if (combinedMessage.Contains("check constraint", StringComparison.OrdinalIgnoreCase)
            || combinedMessage.Contains("23514", StringComparison.OrdinalIgnoreCase))
        {
            return "The provided values violate a system rule. Please review them and try again.";
        }

        if (exception is DbUpdateException)
        {
            return "The record could not be saved because the data conflicts with existing rules. Please review the values and try again.";
        }

        return "The operation could not be completed. Please review the submitted data and try again.";
    }

    private static bool IsThrownByApplication(Exception exception)
        => exception.TargetSite?.DeclaringType?.Assembly == typeof(ExceptionMessageMapper).Assembly;

    private static string BuildCombinedMessage(Exception exception)
    {
        var messages = new List<string>();
        var current = exception;
        while (current is not null)
        {
            if (!string.IsNullOrWhiteSpace(current.Message))
            {
                messages.Add(current.Message);
            }

            current = current.InnerException;
        }

        return string.Join(" ", messages);
    }
}
