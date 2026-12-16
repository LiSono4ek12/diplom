using diplom.Data;
using diplom.Models;
using Microsoft.EntityFrameworkCore;
using Stripe.Checkout;

namespace diplom.Services;

public class OrderExpirationBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OrderExpirationBackgroundService> _logger;

    public OrderExpirationBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<OrderExpirationBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var paymentService = scope.ServiceProvider.GetRequiredService<IOrderPaymentService>();

                var expiredOrders = await context.Orders
                    .AsNoTracking()
                    .Where(o => o.PaymentMethod == PaymentMethod.Stripe
                                && o.Status == OrderStatus.Pending
                                && o.PaymentExpiresAt != null
                                && o.PaymentExpiresAt <= DateTime.UtcNow)
                    .Select(o => new { o.Id, o.StripeSessionId })
                    .ToListAsync(stoppingToken);

                foreach (var order in expiredOrders)
                {
                    // Звірка зі Stripe перед скасуванням на випадок розбіжності статусів
                    if (!string.IsNullOrWhiteSpace(order.StripeSessionId))
                    {
                        try
                        {
                            var sessionService = new SessionService();
                            var session = await sessionService.GetAsync(order.StripeSessionId, cancellationToken: stoppingToken);
                            if (session != null && string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
                            {
                                await paymentService.ConfirmOrderPaymentAsync(order.Id, order.StripeSessionId);
                                _logger.LogInformation("Reconciled Order #{OrderId} as Paid from Stripe before expiration.", order.Id);
                                continue;
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Could not query Stripe session {SessionId} before expiring Order #{OrderId}", order.StripeSessionId, order.Id);
                        }
                    }

                    var released = await paymentService.ReleaseOrderStockAsync(order.Id, OrderStatus.Expired);
                    if (released)
                    {
                        _logger.LogInformation("Order #{OrderId} expired; reserved books returned to stock.", order.Id);

                        if (!string.IsNullOrWhiteSpace(order.StripeSessionId))
                        {
                            try
                            {
                                var sessionService = new SessionService();
                                await sessionService.ExpireAsync(order.StripeSessionId, cancellationToken: stoppingToken);
                            }
                            catch
                            {
                                // Сесія в Stripe вже закрита
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while processing expired orders.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}