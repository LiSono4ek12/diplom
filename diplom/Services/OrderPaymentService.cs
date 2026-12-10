using diplom.Data;
using diplom.Models;
using Microsoft.EntityFrameworkCore;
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

    public OrderPaymentService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<(bool Success, bool AlreadyPaid, string Message)> ConfirmOrderPaymentAsync(int orderId, string? sessionId = null)
    {
        var order = await _context.Orders.FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null)
            return (false, false, "Замовлення не знайдено");

        // Идемпотентность: повторное подтверждение уже оплаченного заказа не меняет остатки и не создаёт дубль
        if (order.Status == OrderStatus.Paid)
            return (true, true, "Замовлення вже оплачено");

        if (order.Status == OrderStatus.Cancelled || order.Status == OrderStatus.Expired)
            return (false, false, $"Неможливо підтвердити оплату для замовлення у статусі {order.Status}");

        var effectiveSessionId = !string.IsNullOrWhiteSpace(sessionId) ? sessionId : order.StripeSessionId;
        if (string.IsNullOrWhiteSpace(effectiveSessionId))
            return (false, false, "Відсутній ідентифікатор сесії Stripe");

        // Проверяем реальный статус и сумму напрямую в Stripe API
        var sessionService = new SessionService();
        var session = await sessionService.GetAsync(effectiveSessionId);

        if (session == null || !string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
            return (false, false, "Оплата ще не підтверджена в Stripe");

        if (session.Metadata != null &&
            session.Metadata.TryGetValue("orderId", out var metaOrderId) &&
            metaOrderId != order.Id.ToString())
        {
            return (false, false, "Сесія Stripe не належить цьому замовленню");
        }

        var expectedAmountCents = (long)Math.Round(order.TotalAmount * 100m, MidpointRounding.AwayFromZero);
        if (session.AmountTotal.HasValue && session.AmountTotal.Value != expectedAmountCents)
            return (false, false, "Сума оплати в Stripe не збігається із сумою замовлення");

        var paymentIntentId = session.PaymentIntentId ?? session.Id;

        // Атомарный перевод Pending -> Paid: если два запроса придут одновременно (редирект + вебхук),
        // сработает только один UPDATE, второй увидит rowsAffected == 0 и вернёт AlreadyPaid = true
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

            return (false, false, $"Замовлення вже перейшло у статус {currentStatus}");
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

            // Атомарно меняем статус только из Pending -> Cancelled/Expired,
            // чтобы исключить двойной возврат книг на склад
            var rowsAffected = await _context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Orders SET Status = {(int)targetStatus} WHERE Id = {orderId} AND Status = {(int)OrderStatus.Pending}");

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