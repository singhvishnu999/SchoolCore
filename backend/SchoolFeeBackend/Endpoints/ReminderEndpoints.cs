using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class ReminderEndpoints
{
    public static WebApplication MapReminderEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .WithTags("Student fees")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // Every signed-in role (Staff too: they work the Defaulters list at the counter). A student of another school
        // answers 404 like an unknown id. The reminder itself is sent from the user's phone/printer; this only records it.
        api.MapPost("/students/{id}/reminders", async (string id, ReminderLogRequest request, ReminderService service, ClaimsPrincipal userPrincipal) =>
        {
            var logged = await service.RecordAsync(id, request.Channel, TenantScope.From(userPrincipal));
            return logged is not null ? Results.Created($"/api/students/{id}", logged) : Results.NotFound();
        })
        .WithName("RecordStudentReminder")
        .Produces<ReminderLogDto>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
