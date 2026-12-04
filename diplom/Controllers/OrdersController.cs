using System.Security.Claims;
using diplom.Data;
using diplom.DTOs;
using diplom.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace diplom.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class OrdersController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;

    public OrdersController(AppDbContext context, IConfiguration configuration)
    {
        _context = context;
        _configuration = configuration;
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

            // Сортуємо за BookId, щоб при одночасних замовленнях кількох книжок не виникав deadlock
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

            foreach (var item in cartItems)
            {
                if (item.Quantity <= 0 || item.Book == null || item.Book.Price < 0)
                {
                    await transaction.RollbackAsync();
                    actionResult = BadRequest(new
                    {
                        code = "INVALID_CART_ITEM",
                        message = "Некоректні дані позиції в кошику"
                    });
                    return;
                }

                // Атомарне списання на рівні SQL Server із блокуванням рядка:
                // якщо залишився 1 примірник, другий паралельний запит отримає rowsAffected == 0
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
            }

            // Якщо хоча б однієї книжки не вистачило — відкочуємо всю транзакцію,
            // кошик не змінюється, списані залишки інших позицій повертаються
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

            var paymentId = $"PAY-{Guid.NewGuid():N}";
            var order = new Order
            {
                UserId = userId,
                OrderDate = DateTime.UtcNow,
                TotalAmount = totalAmount,
                Status = OrderStatus.Pending,
                ShippingAddress = dto.ShippingAddress.Trim(),
                PaymentId = paymentId,
                OrderItems = orderItems
            };

            _context.Orders.Add(order);
            _context.CartItems.RemoveRange(cartItems);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var frontendUrl = (_configuration["FrontendUrl"] ?? "http://localhost:3000").TrimEnd('/');
            var paymentUrl = $"{frontendUrl}/payment/{order.Id}?paymentId={paymentId}";

            actionResult = Ok(new
            {
                OrderId = order.Id,
                order.TotalAmount,
                Status = order.Status.ToString(),
                order.PaymentId,
                PaymentUrl = paymentUrl
            });
        });

        return actionResult!;
    }
}