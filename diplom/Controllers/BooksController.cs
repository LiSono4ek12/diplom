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
public class BooksController : ControllerBase
{
    private readonly AppDbContext _context;

    public BooksController(AppDbContext context)
    {
        _context = context;
    }

    private bool TryGetUserId(out Guid userId)
    {
        var idStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(idStr, out userId);
    }

    [HttpGet("price-range")]
    public async Task<ActionResult<object>> GetPriceRange()
    {
        if (!await _context.Books.AnyAsync())
            return Ok(new { minPrice = 0m, maxPrice = 0m });

        var minPrice = await _context.Books.MinAsync(b => b.Price);
        var maxPrice = await _context.Books.MaxAsync(b => b.Price);

        return Ok(new { minPrice, maxPrice });
    }

    [HttpGet]
    public async Task<ActionResult<object>> GetBooks(
        [FromQuery] int? categoryId,
        [FromQuery] int? authorId,
        [FromQuery] string? searchTerm,
        [FromQuery] decimal? minPrice,
        [FromQuery] decimal? maxPrice,
        [FromQuery] string? sortBy,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10)
    {
        if (page < 1 || pageSize < 1 || pageSize > 100)
            return BadRequest(new { message = "Invalid pagination parameters" });

        if ((minPrice.HasValue && minPrice.Value < 0) || (maxPrice.HasValue && maxPrice.Value < 0))
            return BadRequest(new { message = "Price cannot be negative" });

        if (minPrice.HasValue && maxPrice.HasValue && minPrice.Value > maxPrice.Value)
            return BadRequest(new { message = "minPrice cannot be greater than maxPrice" });

        var query = _context.Books
            .Include(b => b.Category)
            .Include(b => b.Author)
            .AsQueryable();

        if (categoryId.HasValue)
            query = query.Where(b => b.CategoryId == categoryId.Value);

        if (authorId.HasValue)
            query = query.Where(b => b.AuthorId == authorId.Value);

        if (minPrice.HasValue)
            query = query.Where(b => b.Price >= minPrice.Value);

        if (maxPrice.HasValue)
            query = query.Where(b => b.Price <= maxPrice.Value);

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.ToLower();
            query = query.Where(b =>
                b.Title.ToLower().Contains(term) ||
                b.Description.ToLower().Contains(term) ||
                (b.Author != null && (b.Author.FirstName.ToLower().Contains(term) || b.Author.LastName.ToLower().Contains(term))));
        }

        query = sortBy?.ToLower() switch
        {
            "price_asc" => query.OrderBy(b => b.Price),
            "price_desc" => query.OrderByDescending(b => b.Price),
            "title" => query.OrderBy(b => b.Title),
            _ => query.OrderByDescending(b => b.Id)
        };

        var totalItems = await query.CountAsync();
        var books = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(b => new BookDto
            {
                Id = b.Id,
                Title = b.Title,
                Description = b.Description,
                Price = b.Price,
                StockQuantity = b.StockQuantity,
                CoverImageUrl = b.CoverImageUrl,
                CategoryId = b.CategoryId,
                CategoryName = b.Category != null ? b.Category.Name : string.Empty,
                AuthorId = b.AuthorId,
                AuthorFullName = b.Author != null ? $"{b.Author.FirstName} {b.Author.LastName}" : string.Empty,
                AuthorUserId = b.Author != null ? b.Author.UserId : null
            })
            .ToListAsync();

        return Ok(new
        {
            TotalItems = totalItems,
            Page = page,
            PageSize = pageSize,
            TotalPages = (int)Math.Ceiling((double)totalItems / pageSize),
            Items = books
        });
    }

    [HttpGet("my")]
    [Authorize(Roles = "Author,Admin")]
    public async Task<ActionResult<IEnumerable<BookDto>>> GetMyBooks()
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var books = await _context.Books
            .Include(b => b.Category)
            .Include(b => b.Author)
            .Where(b => b.Author != null && b.Author.UserId == userId)
            .OrderByDescending(b => b.Id)
            .Select(b => new BookDto
            {
                Id = b.Id,
                Title = b.Title,
                Description = b.Description,
                Price = b.Price,
                StockQuantity = b.StockQuantity,
                CoverImageUrl = b.CoverImageUrl,
                CategoryId = b.CategoryId,
                CategoryName = b.Category != null ? b.Category.Name : string.Empty,
                AuthorId = b.AuthorId,
                AuthorFullName = b.Author != null ? $"{b.Author.FirstName} {b.Author.LastName}" : string.Empty,
                AuthorUserId = b.Author != null ? b.Author.UserId : null
            })
            .ToListAsync();

        return Ok(books);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<BookDto>> GetBook(int id)
    {
        var book = await _context.Books
            .Include(b => b.Category)
            .Include(b => b.Author)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (book == null)
            return NotFound(new { message = "Book not found" });

        return new BookDto
        {
            Id = book.Id,
            Title = book.Title,
            Description = book.Description,
            Price = book.Price,
            StockQuantity = book.StockQuantity,
            CoverImageUrl = book.CoverImageUrl,
            CategoryId = book.CategoryId,
            CategoryName = book.Category?.Name ?? string.Empty,
            AuthorId = book.AuthorId,
            AuthorFullName = book.Author != null ? $"{book.Author.FirstName} {book.Author.LastName}" : string.Empty,
            AuthorUserId = book.Author?.UserId
        };
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Author")]
    public async Task<ActionResult<BookDto>> CreateBook([FromBody] CreateBookDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var category = await _context.Categories.FindAsync(dto.CategoryId);
        if (category == null)
            return BadRequest(new { message = "Category does not exist" });

        Author? author;
        if (User.IsInRole("Admin"))
        {
            if (!dto.AuthorId.HasValue)
                return BadRequest(new { message = "AuthorId is required for Admin" });

            author = await _context.Authors.FindAsync(dto.AuthorId.Value);
            if (author == null)
                return BadRequest(new { message = "Author does not exist" });
        }
        else
        {
            // Роль Author: автоматически привязываем книгу к его профилю автора
            author = await _context.Authors.FirstOrDefaultAsync(a => a.UserId == userId);
            if (author == null)
            {
                var user = await _context.Users.FindAsync(userId);
                if (user == null)
                    return Unauthorized();

                author = new Author
                {
                    FirstName = user.FirstName ?? string.Empty,
                    LastName = user.LastName ?? string.Empty,
                    UserId = user.Id
                };
                _context.Authors.Add(author);
                await _context.SaveChangesAsync();
            }
        }

        var book = new Book
        {
            Title = dto.Title,
            Description = dto.Description,
            Price = dto.Price,
            StockQuantity = dto.StockQuantity,
            CoverImageUrl = dto.CoverImageUrl,
            CategoryId = category.Id,
            AuthorId = author.Id
        };

        _context.Books.Add(book);
        await _context.SaveChangesAsync();

        var resultDto = new BookDto
        {
            Id = book.Id,
            Title = book.Title,
            Description = book.Description,
            Price = book.Price,
            StockQuantity = book.StockQuantity,
            CoverImageUrl = book.CoverImageUrl,
            CategoryId = category.Id,
            CategoryName = category.Name,
            AuthorId = author.Id,
            AuthorFullName = $"{author.FirstName} {author.LastName}",
            AuthorUserId = author.UserId
        };

        return CreatedAtAction(nameof(GetBook), new { id = book.Id }, resultDto);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = "Admin,Author")]
    public async Task<IActionResult> UpdateBook(int id, [FromBody] CreateBookDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var book = await _context.Books
            .Include(b => b.Author)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (book == null)
            return NotFound(new { message = "Book not found" });

        var isAdmin = User.IsInRole("Admin");
        var isOwner = book.Author != null && book.Author.UserId == userId;

        if (!isAdmin && !isOwner)
            return StatusCode(403, new { message = "Ви можете редагувати лише власні книжки" });

        var categoryExists = await _context.Categories.AnyAsync(c => c.Id == dto.CategoryId);
        if (!categoryExists)
            return BadRequest(new { message = "Category does not exist" });

        if (isAdmin && dto.AuthorId.HasValue)
        {
            var authorExists = await _context.Authors.AnyAsync(a => a.Id == dto.AuthorId.Value);
            if (!authorExists)
                return BadRequest(new { message = "Author does not exist" });

            book.AuthorId = dto.AuthorId.Value;
        }

        book.Title = dto.Title;
        book.Description = dto.Description;
        book.Price = dto.Price;
        book.StockQuantity = dto.StockQuantity;
        book.CoverImageUrl = dto.CoverImageUrl;
        book.CategoryId = dto.CategoryId;

        await _context.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin,Author")]
    public async Task<IActionResult> DeleteBook(int id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var book = await _context.Books
            .Include(b => b.Author)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (book == null)
            return NotFound(new { message = "Book not found" });

        var isAdmin = User.IsInRole("Admin");
        var isOwner = book.Author != null && book.Author.UserId == userId;

        if (!isAdmin && !isOwner)
            return StatusCode(403, new { message = "Ви можете видаляти лише власні книжки" });

        _context.Books.Remove(book);
        await _context.SaveChangesAsync();
        return NoContent();
    }
}