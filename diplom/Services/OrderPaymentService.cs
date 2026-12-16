using diplom.Data;
using diplom.Models;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Stripe.Checkout;

namespace diplom.Services;

public interface IOrderPaymentService
{
    Task<(bool Success, bool AlreadyPaid, string Message)> ConfirmOrderPaymentAsync(int orderId, string? sessionId = null);
    Task<bool> ReleaseOrderStockAsync(int orderId, OrderStatus targetStatus);
}

public class OrderPaymentService : IOrderPaymentService
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly ILogger<OrderPaymentService> _logger;

    public OrderPaymentService(
        AppDbContext context,
        IConfiguration configuration,
        ILogger<OrderPaymentService> logger)
    {
        _context = context;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<(bool Success, bool AlreadyPaid, string Message)> ConfirmOrderPaymentAsync(int orderId, string? sessionId = null)
    {
        var order = await _context.Orders.FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null)
            return (false, false, "Замовлення не знайдено");

        if (order.PaymentMethod != Models.PaymentMethod.Stripe)
            return (false, false, "Для цього замовлення обрано післяплату, онлайн-підтвердження не потрібне");

        // Ідемпотентність: повторне підтвердження повертає успіх без повторного списання
        if (order.Status == OrderStatus.Paid)
            return (true, true, "Замовлення вже оплачено");

        var effectiveSessionId = !string.IsNullOrWhiteSpace(sessionId) ? sessionId.Trim() : order.StripeSessionId;
        if (string.IsNullOrWhiteSpace(effectiveSessionId))
            return (false, false, "Відсутній ідентифікатор сесії Stripe");

        // Перевірка, що передана сесія належить саме цьому замовленню
        if (!string.IsNullOrWhiteSpace(order.StripeSessionId) &&
            !string.Equals(order.StripeSessionId, effectiveSessionId, StringComparison.Ordinal))
        {
            return (false, false, "Переданий session_id не відповідає сесії цього замовлення");
        }

        var sessionService = new SessionService();
        var session = await sessionService.GetAsync(effectiveSessionId);

        if (session == null || !string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
            return (false, false, "Оплата ще не підтверджена в Stripe");

        // Перевірка прив'язки в метаданих та ClientReferenceId
        var metaMatches = session.Metadata != null &&
                          session.Metadata.TryGetValue("orderId", out var metaOrderId) &&
                          metaOrderId == order.Id.ToString();
        var refMatches = session.ClientReferenceId == order.Id.ToString();

        if (!metaMatches && !refMatches)
            return (false, false, "Сесія Stripe належить іншому замовленню");

        // Перевірка суми та валюти замовлення
        var expectedAmountCents = (long)Math.Round(order.TotalAmount * 100m, MidpointRounding.AwayFromZero);
        if (!session.AmountTotal.HasValue || session.AmountTotal.Value != expectedAmountCents)
            return (false, false, "Сума оплати в Stripe не збігається із сумою замовлення");

        var expectedCurrency = (_configuration["Stripe:Currency"] ?? "uah").ToLowerInvariant();
        if (!string.Equals(session.Currency, expectedCurrency, StringComparison.OrdinalIgnoreCase))
            return (false, false, $"Валюта оплати ({session.Currency}) не збігається з валютою замовлення ({expectedCurrency})");

        // Розбіжність статусів: замовлення вже скасовано/прострочено в БД (запас повернуто в продаж),
        // але прийшла запізніла оплата зі Stripe -> оформлюємо автоматичне повернення коштів (refund)
        if (order.Status == OrderStatus.Cancelled || order.Status == OrderStatus.Expired)
        {
            _logger.LogWarning(
                "Status divergence detected for Order #{OrderId}: DB status is {Status}, but Stripe session {SessionId} is paid.",
                order.Id, order.Status, effectiveSessionId);

            if (!string.IsNullOrWhiteSpace(session.PaymentIntentId))
            {
                try
                {
                    var refundService = new RefundService();
                    await refundService.CreateAsync(new RefundCreateOptions
                    {
                        PaymentIntent = session.PaymentIntentId,
                        Reason = RefundReasons.RequestedByCustomer
                    });
                    return (false, false, $"Замовлення вже було у статусі {order.Status}, кошти автоматично повернуто покупцю в Stripe");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to auto-refund divergent payment for Order #{OrderId}", order.Id);
                }
            }

            return (false, false, $"Замовлення вже у статусі {order.Status} і потребує ручного повернення коштів");
        }

        var paymentIntentId = session.PaymentIntentId ?? session.Id;

        // Атомарний перехід Pending -> Paid
        var rowsAffected = await _context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Orders SET Status = {(int)OrderStatus.Paid}, PaidAt = {DateTime.UtcNow}, PaymentId = {paymentIntentId} WHERE Id = {order.Id} AND Status = {(int)OrderStatus.Pending}");

        if (rowsAffected == 0)
        {
            var currentStatus = await _context.Orders
                .AsNoTracking()
                .Where(o => o.Id == order.Id)
                .Select(o => o.Status)
                .FirstOrDefaultAsync();

            if (currentStatus == OrderStatus.Paid)
                return (true, true, "Замовлення вже оплачено");

            return (false, false, $"Замовлення перейшло у статус {currentStatus}");
        }

        return (true, false, "Оплату успішно підтверджено");
    }

    public async Task<bool> ReleaseOrderStockAsync(int orderId, OrderStatus targetStatus)
    {
        if (targetStatus != OrderStatus.Cancelled && targetStatus != OrderStatus.Expired)
            throw new ArgumentException("Target status must be Cancelled or Expired", nameof(targetStatus));

        var strategy = _context.Database.CreateExecutionStrategy();
        var released = false;

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            int rowsAffected;
            if (targetStatus == OrderStatus.Expired)
            {
                rowsAffected = await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE Orders SET Status = {(int)OrderStatus.Expired} WHERE Id = {orderId} AND Status = {(int)OrderStatus.Pending}");
            }
            else
            {
                rowsAffected = await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE Orders SET Status = {(int)OrderStatus.Cancelled} WHERE Id = {orderId} AND Status IN ({(int)OrderStatus.Pending}, {(int)OrderStatus.AwaitingCashOnDelivery})");
            }

            if (rowsAffected == 0)
            {
                await transaction.RollbackAsync();
                released = false;
                return;
            }

            var items = await _context.OrderItems
                .AsNoTracking()
                .Where(oi => oi.OrderId == orderId)
                .OrderBy(oi => oi.BookId)
                .ToListAsync();

            foreach (var item in items)
            {
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE Books SET StockQuantity = StockQuantity + {item.Quantity} WHERE Id = {item.BookId}");
            }

            await transaction.CommitAsync();
            released = true;
        });

        return released;
    }
}