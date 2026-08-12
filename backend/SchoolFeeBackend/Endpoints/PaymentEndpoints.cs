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
            var success = await paymentService.VoidPaymentAsync(id, request, schoolId);
            return success ? Results.NoContent() : Results.NotFound();
        });

        return app;
    }
}
