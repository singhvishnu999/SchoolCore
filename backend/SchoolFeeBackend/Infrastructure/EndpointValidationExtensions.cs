using System.ComponentModel.DataAnnotations;

namespace SchoolFeeBackend.Infrastructure;

public static class EndpointValidationExtensions
{
    public static RouteGroupBuilder AddRequestValidation(this RouteGroupBuilder builder)
    {
        return builder.AddEndpointFilterFactory((_, next) => async invocationContext =>
        {
            foreach (var argument in invocationContext.Arguments)
            {
                if (argument is null || argument is CancellationToken)
                {
                    continue;
                }

                var argumentType = argument.GetType();
                if (IsSimpleType(argumentType))
                {
                    continue;
                }

                var validationResults = new List<ValidationResult>();
                var validationContext = new ValidationContext(argument);
                if (!Validator.TryValidateObject(argument, validationContext, validationResults, validateAllProperties: true))
                {
                    var errors = validationResults
                        .SelectMany(result => result.MemberNames.Any()
                            ? result.MemberNames.Select(member => new KeyValuePair<string, string[]>(member, new[] { result.ErrorMessage ?? "Invalid value" }))
                            : new[] { new KeyValuePair<string, string[]>("", new[] { result.ErrorMessage ?? "Invalid value" }) })
                        .GroupBy(item => item.Key)
                        .ToDictionary(group => group.Key, group => group.SelectMany(item => item.Value).ToArray());

                    return Results.ValidationProblem(errors);
                }
            }

            return await next(invocationContext);
        });
    }

    public static TBuilder AddRequestValidation<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        return builder.AddEndpointFilterFactory((_, next) => async invocationContext =>
        {
            foreach (var argument in invocationContext.Arguments)
            {
                if (argument is null || argument is CancellationToken)
                {
                    continue;
                }

                var argumentType = argument.GetType();
                if (IsSimpleType(argumentType))
                {
                    continue;
                }

                var validationResults = new List<ValidationResult>();
                var validationContext = new ValidationContext(argument);
                if (!Validator.TryValidateObject(argument, validationContext, validationResults, validateAllProperties: true))
                {
                    var errors = validationResults
                        .SelectMany(result => result.MemberNames.Any()
                            ? result.MemberNames.Select(member => new KeyValuePair<string, string[]>(member, new[] { result.ErrorMessage ?? "Invalid value" }))
                            : new[] { new KeyValuePair<string, string[]>("", new[] { result.ErrorMessage ?? "Invalid value" }) })
                        .GroupBy(item => item.Key)
                        .ToDictionary(group => group.Key, group => group.SelectMany(item => item.Value).ToArray());

                    return Results.ValidationProblem(errors);
                }
            }

            return await next(invocationContext);
        });
    }

    private static bool IsSimpleType(Type type)
    {
        return type.IsPrimitive
            || type.IsEnum
            || type == typeof(string)
            || type == typeof(decimal)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(TimeSpan)
            || type == typeof(Guid)
            || type == typeof(Uri)
            || type == typeof(CancellationToken)
            || (Nullable.GetUnderlyingType(type) is not null && IsSimpleType(Nullable.GetUnderlyingType(type)!));
    }
}
