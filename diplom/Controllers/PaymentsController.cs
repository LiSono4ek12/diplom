using diplom.Models;
using diplom.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Stripe;
using Stripe.Checkout;

namespace diplom.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PaymentsController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly IOrderPaymentService _paymentService;

    public PaymentsController(IConfiguration configuration, IOrderPaymentService paymentService)
    {
        _configuration = configuration;
        _paymentService = paymentService;
    }

    [HttpPost("webhook")]
    [AllowAnonymous]
    public async Task<IActionResult> StripeWebhook()
    {
        var json = await new StreamReader(HttpContext.Request.Body).ReadToEndAsync();
        var webhookSecret = _configuration["Stripe:WebhookSecret"];

        Event stripeEvent;
        try
        {
            var signatureHeader = Request.Headers["Stripe-Signature"];
            stripeEvent = EventUtility.ConstructEvent(json, signatureHeader, webhookSecret);
        }
        catch (StripeException ex)
        {
            return BadRequest(new { message = $"Invalid Stripe signature: {ex.Message}" });
        }

        if (stripeEvent.Type == EventTypes.CheckoutSessionCompleted)
        {
            if (stripeEvent.Data.Object is Session session &&
                session.Metadata != null &&
                session.Metadata.TryGetValue("orderId", out var orderIdStr) &&
                int.TryParse(orderIdStr, out var orderId))
            {
                await _paymentService.ConfirmOrderPaymentAsync(orderId, session.Id);
            }
        }
        else if (stripeEvent.Type == EventTypes.CheckoutSessionExpired)
        {
            if (stripeEvent.Data.Object is Session session &&
                session.Metadata != null &&
                session.Metadata.TryGetValue("orderId", out var orderIdStr) &&
                int.TryParse(orderIdStr, out var orderId))
            {
                await _paymentService.ReleaseOrderStockAsync(orderId, OrderStatus.Expired);
            }
        }

        return Ok();
    }
}