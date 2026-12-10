using System.Security.Claims;
using diplom.Data;
using diplom.DTOs;
using diplom.Models;
using diplom.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Stripe.Checkout;

namespace diplom.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class OrdersController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly IOrderPaymentService _paymentService;

    public OrdersController(
        AppDbContext context,
        IConfiguration configuration,
        IOrderPaymentService paymentService)
    {
        _context = context;
        _configuration = configuration;
        _paymentService = paymentService;
    }

    private bool TryGetUserId(out Guid userId)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(userIdStr, out userId);
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<OrderDto>>> GetUserOrders()
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        return await _context.Orders
            .Where(o => o.UserId == userId)
            .Include(o => o.OrderItems)
            .ThenInclude(oi => oi.Book)
            .OrderByDescending(o => o.OrderDate)
            .Select(o => new OrderDto
            {
                Id = o.Id,
                OrderDate = o.OrderDate,
                TotalAmount = o.TotalAmount,
                Status = o.Status.ToString(),
                ShippingAddress = o.ShippingAddress,
                StripeSessionId = o.StripeSessionId,
                PaymentId = o.PaymentId,
                PaymentExpiresAt = o.PaymentExpiresAt,
                PaidAt = o.PaidAt,
                Items = o.OrderItems.Select(oi => new OrderItemDto
                {
                    BookId = oi.BookId,
                    BookTitle = oi.Book != null ? oi.Book.Title : string.Empty,
                    Quantity = oi.Quantity,
                    UnitPrice = oi.UnitPrice
                }).ToList()
            })
            .ToListAsync();
    }

    [HttpPost("checkout")]
    public async Task<IActionResult> Checkout([FromBody] CheckoutDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(dto.ShippingAddress) || dto.ShippingAddress.Trim().Length < 5)
        {
            return BadRequest(new
            {
                code = "INVALID_ADDRESS",
                message = "Вкажіть коректну адресу доставки (мінімум 5 символів)"
            });
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        IActionResult? actionResult = null;

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var cartItems = await _context.CartItems
                .Include(c => c.Book)
                .Where(c => c.UserId == userId)
                .OrderBy(c => c.BookId)
                .ToListAsync();

            if (!cartItems.Any())
            {
                await transaction.RollbackAsync();
                actionResult = BadRequest(new
                {
                    code = "EMPTY_CART",
                    message = "Кошик порожній"
                });
                return;
            }

            decimal totalAmount = 0;
            var orderItems = new List<OrderItem>();
            var shortages = new List<StockShortageDto>();
            var stripeLineItems = new List<SessionLineItemOptions>();
            var currency = (_configuration["Stripe:Currency"] ?? "uah").ToLowerInvariant();

            foreach (var item in cartItems)
            {
                if (item.Quantity <= 0 || item.Book == null || item.Book.Price <= 0)
                {
                    await transaction.RollbackAsync();
                    actionResult = BadRequest(new
                    {
                        code = "INVALID_CART_ITEM",
                        message = "Некоректні дані позиції в кошику"
                    });
                    return;
                }

                // Повторна атомарна перевірка та резервування залишку під час оформлення
                var rowsAffected = await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE Books SET StockQuantity = StockQuantity - {item.Quantity} WHERE Id = {item.BookId} AND StockQuantity >= {item.Quantity}");

                if (rowsAffected == 0)
                {
                    var actualStock = await _context.Books
                        .AsNoTracking()
                        .Where(b => b.Id == item.BookId)
                        .Select(b => b.StockQuantity)
                        .FirstOrDefaultAsync();

                    shortages.Add(new StockShortageDto
                    {
                        BookId = item.BookId,
                        BookTitle = item.Book.Title,
                        RequestedQuantity = item.Quantity,
                        AvailableStock = actualStock
                    });
                    continue;
                }

                var unitPrice = item.Book.Price;
                totalAmount += unitPrice * item.Quantity;

                orderItems.Add(new OrderItem
                {
                    BookId = item.BookId,
                    Quantity = item.Quantity,
                    UnitPrice = unitPrice
                });

                stripeLineItems.Add(new SessionLineItemOptions
                {
                    Quantity = item.Quantity,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = currency,
                        UnitAmount = (long)Math.Round(unitPrice * 100m, MidpointRounding.AwayFromZero),
                        ProductData = new SessionLineItemPriceDataProductDataOptions
                        {
                            Name = item.Book.Title
                        }
                    }
                });
            }

            if (shortages.Any())
            {
                await transaction.RollbackAsync();
                actionResult = BadRequest(new
                {
                    code = "INSUFFICIENT_STOCK",
                    message = "Недостатньо примірників на складі для оформлення замовлення",
                    shortages
                });
                return;
            }

            // Stripe вимагає мінімум 30 хвилин для ExpiresAt сесії
            var expiresAt = DateTime.UtcNow.AddMinutes(30);

            var order = new Order
            {
                UserId = userId,
                OrderDate = DateTime.UtcNow,
                TotalAmount = totalAmount,
                Status = OrderStatus.Pending,
                ShippingAddress = dto.ShippingAddress.Trim(),
                PaymentExpiresAt = expiresAt,
                OrderItems = orderItems
            };

            _context.Orders.Add(order);
            _context.CartItems.RemoveRange(cartItems);
            await _context.SaveChangesAsync();

            var frontendUrl = (_configuration["FrontendUrl"] ?? "http://localhost:3000").TrimEnd('/');
            var userEmail = User.FindFirstValue(ClaimTypes.Email);

            var sessionOptions = new SessionCreateOptions
            {
                Mode = "payment",
                LineItems = stripeLineItems,
                ClientReferenceId = order.Id.ToString(),
                CustomerEmail = userEmail,
                ExpiresAt = expiresAt,
                Metadata = new Dictionary<string, string>
                {
                    { "orderId", order.Id.ToString() }
                },
                SuccessUrl = $"{frontendUrl}/payment/success?orderId={order.Id}&session_id={{CHECKOUT_SESSION_ID}}",
                CancelUrl = $"{frontendUrl}/payment/cancel?orderId={order.Id}"
            };

            var sessionService = new SessionService();
            var session = await sessionService.CreateAsync(sessionOptions);

            order.StripeSessionId = session.Id;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            actionResult = Ok(new
            {
                OrderId = order.Id,
                order.TotalAmount,
                Status = order.Status.ToString(),
                ExpiresAt = order.PaymentExpiresAt,
                StripeSessionId = session.Id,
                PaymentUrl = session.Url
            });
        });

        return actionResult!;
    }

    [HttpPost("{id:int}/confirm-payment")]
    public async Task<IActionResult> ConfirmPayment(int id, [FromBody] ConfirmStripePaymentDto? dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var belongsToUser = await _context.Orders
            .AsNoTracking()
            .AnyAsync(o => o.Id == id && o.UserId == userId);

        if (!belongsToUser)
            return NotFound(new { message = "Замовлення не знайдено" });

        var result = await _paymentService.ConfirmOrderPaymentAsync(id, dto?.SessionId);
        if (!result.Success)
            return BadRequest(new { message = result.Message });

        return Ok(new
        {
            orderId = id,
            status = OrderStatus.Paid.ToString(),
            alreadyPaid = result.AlreadyPaid,
            message = result.Message
        });
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> CancelOrder(int id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var order = await _context.Orders
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

        if (order == null)
            return NotFound(new { message = "Замовлення не знайдено" });

        if (order.Status == OrderStatus.Cancelled)
            return Ok(new { orderId = id, status = OrderStatus.Cancelled.ToString(), message = "Замовлення вже скасовано" });

        if (order.Status != OrderStatus.Pending)
            return BadRequest(new { message = $"Неможливо скасувати замовлення у статусі {order.Status}" });

        var released = await _paymentService.ReleaseOrderStockAsync(id, OrderStatus.Cancelled);
        if (!released)
            return BadRequest(new { message = "Не вдалося скасувати замовлення" });

        if (!string.IsNullOrWhiteSpace(order.StripeSessionId))
        {
            try
            {
                var sessionService = new SessionService();
                await sessionService.ExpireAsync(order.StripeSessionId);
            }
            catch
            {
                // Сесія в Stripe вже закрита
            }
        }

        return Ok(new
        {
            orderId = id,
            status = OrderStatus.Cancelled.ToString(),
            message = "Замовлення скасовано, зарезервовані книжки повернуто у продаж"
        });
    }
}