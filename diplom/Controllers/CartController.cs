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
public class CartController : ControllerBase
{
    private readonly AppDbContext _context;

    public CartController(AppDbContext context)
    {
        _context = context;
    }

    private bool TryGetUserId(out Guid userId)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(userIdStr, out userId);
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<CartItemDto>>> GetCart()
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var items = await _context.CartItems
            .Include(c => c.Book)
            .Where(c => c.UserId == userId)
            .Select(c => new CartItemDto
            {
                Id = c.Id,
                BookId = c.BookId,
                BookTitle = c.Book != null ? c.Book.Title : string.Empty,
                Price = c.Book != null ? c.Book.Price : 0,
                Quantity = c.Quantity
            })
            .ToListAsync();

        return Ok(items);
    }

    [HttpPost]
    public async Task<IActionResult> AddToCart([FromBody] AddToCartDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        if (dto.Quantity <= 0)
            return BadRequest(new { code = "INVALID_QUANTITY", message = "Кількість має бути більшою за 0" });

        var book = await _context.Books.FindAsync(dto.BookId);
        if (book == null)
            return NotFound(new { message = "Книжку не знайдено" });

        var existingItem = await _context.CartItems
            .FirstOrDefaultAsync(c => c.UserId == userId && c.BookId == dto.BookId);

        var currentInCart = existingItem?.Quantity ?? 0;
        var desiredTotal = currentInCart + dto.Quantity;

        if (book.StockQuantity <= 0 || desiredTotal > book.StockQuantity)
        {
            return BadRequest(new
            {
                code = "INSUFFICIENT_STOCK",
                message = book.StockQuantity <= 0
                    ? "Книжки немає в наявності"
                    : $"Доступно лише {book.StockQuantity} шт. (у кошику вже {currentInCart} шт.)",
                bookId = book.Id,
                requestedQuantity = desiredTotal,
                availableStock = book.StockQuantity
            });
        }

        if (existingItem != null)
        {
            existingItem.Quantity = desiredTotal;
        }
        else
        {
            _context.CartItems.Add(new CartItem
            {
                UserId = userId,
                BookId = dto.BookId,
                Quantity = dto.Quantity
            });
        }

        await _context.SaveChangesAsync();
        return Ok(new { message = "Книжку додано до кошика" });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateQuantity(int id, [FromBody] UpdateCartQuantityDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var item = await _context.CartItems
            .Include(c => c.Book)
            .FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);

        if (item == null)
            return NotFound(new { message = "Позицію в кошику не знайдено" });

        if (dto.Quantity <= 0)
        {
            _context.CartItems.Remove(item);
            await _context.SaveChangesAsync();
            return Ok(new { message = "Позицію видалено з кошика" });
        }

        var availableStock = item.Book?.StockQuantity ?? 0;
        if (dto.Quantity > availableStock)
        {
            return BadRequest(new
            {
                code = "INSUFFICIENT_STOCK",
                message = $"Доступно лише {availableStock} шт.",
                bookId = item.BookId,
                requestedQuantity = dto.Quantity,
                availableStock
            });
        }

        item.Quantity = dto.Quantity;
        await _context.SaveChangesAsync();
        return Ok(new { message = "Кількість оновлено" });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> RemoveItem(int id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var item = await _context.CartItems
            .FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);

        if (item == null)
            return NotFound(new { message = "Позицію не знайдено" });

        _context.CartItems.Remove(item);
        await _context.SaveChangesAsync();
        return NoContent();
    }
}