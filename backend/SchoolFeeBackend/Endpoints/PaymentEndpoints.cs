using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class PaymentEndpoints
{
    public static WebApplication MapPaymentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapPost("/payments", async (PaymentCreateRequest request, PaymentService paymentService, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            // Concessions reduce what the family owes, so only Admin/SuperAdmin may grant them.
            if (request.ConcessionGiven > 0 && !userPrincipal.IsInRole("Admin") && !userPrincipal.IsInRole("SuperAdmin"))
            {
                return Results.Problem(
                    detail: "Only an Admin can give a concession.",
                    statusCode: StatusCodes.Status403Forbidden);
            }
            // Record the authenticated user, not a client-supplied name, so receipts and the audit trail cannot be forged.
            request = request with { ReceivedBy = userPrincipal.Identity?.Name ?? request.ReceivedBy };
            var payment = await paymentService.CreatePaymentAsync(request, schoolId);
            return payment is not null ? Results.Created($"/api/payments/{payment.Id}", payment) : Results.NotFound();
        });

        api.MapGet("/payments/{id}", async (string id, PaymentService paymentService, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var payment = await paymentService.GetPaymentAsync(id, schoolId);
            return payment is not null ? Results.Ok(payment) : Results.NotFound();
        });

        api.MapPost("/payments/{id}/void", async (string id, PaymentVoidRequest request, PaymentService paymentService, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            request = request with { ChangedBy = userPrincipal.Identity?.Name ?? request.ChangedBy };
            var success = await paymentService.VoidPaymentAsync(id, request, schoolId);
            return success ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        return app;
    }
}
