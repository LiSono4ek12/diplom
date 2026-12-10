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
                    .Where(o => o.Status == OrderStatus.Pending && o.PaymentExpiresAt <= DateTime.UtcNow)
                    .Select(o => new { o.Id, o.StripeSessionId })
                    .ToListAsync(stoppingToken);

                foreach (var order in expiredOrders)
                {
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
                                // Сессия в Stripe могла уже истечь автоматически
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