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
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .WithTags("Payments")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // A student or payment of another school answers 404, exactly like an unknown id.
        api.MapPost("/payments", async (PaymentCreateRequest request, PaymentService paymentService, ClaimsPrincipal userPrincipal) =>
        {
            // Concessions reduce what the family owes, so only Admin/SuperAdmin may grant them.
            if (Money.Round(request.ConcessionGiven) > 0 && !userPrincipal.IsInRole("Admin") && !userPrincipal.IsInRole("SuperAdmin"))
            {
                return Results.Problem(
                    detail: "Only an Admin can give a concession.",
                    statusCode: StatusCodes.Status403Forbidden);
            }
            // Record the authenticated user, not a client-supplied name, so receipts and the audit trail cannot be forged.
            request = request with { ReceivedBy = userPrincipal.Identity?.Name ?? request.ReceivedBy };
            var payment = await paymentService.CreatePaymentAsync(request, TenantScope.From(userPrincipal));
            return payment is not null ? Results.Created($"/api/payments/{payment.Id}", PaymentService.ToDto(payment)) : Results.NotFound();
        })
        .WithName("CreatePayment")
        .Produces<PaymentDto>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/payments/{id}", async (string id, PaymentService paymentService, ClaimsPrincipal userPrincipal) =>
        {
            var payment = await paymentService.GetPaymentAsync(id, TenantScope.From(userPrincipal));
            return payment is not null ? Results.Ok(PaymentService.ToDto(payment)) : Results.NotFound();
        })
        .WithName("GetPayment")
        .Produces<PaymentDto>()
        .ProducesProblem(StatusCodes.Status404NotFound);

        // Everything the printed receipt shows (school letterhead, father's name, what each allocation settled, balance).
        api.MapGet("/payments/{id}/receipt", async (string id, PaymentService paymentService, ClaimsPrincipal userPrincipal) =>
        {
            var receipt = await paymentService.GetReceiptAsync(id, TenantScope.From(userPrincipal));
            return receipt is not null ? Results.Ok(receipt) : Results.NotFound();
        })
        .WithName("GetPaymentReceipt")
        .Produces<ReceiptDto>()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/payments/{id}/void", async (string id, PaymentVoidRequest request, PaymentService paymentService, ClaimsPrincipal userPrincipal) =>
        {
            request = request with { ChangedBy = userPrincipal.Identity?.Name ?? request.ChangedBy };
            var success = await paymentService.VoidPaymentAsync(id, request, TenantScope.From(userPrincipal));
            return success ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("VoidPayment")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
