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
                AuthorFullName = b.Author != null ? $"{b.Author.FirstName} {b.Author.LastName}" : string.Empty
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
            AuthorFullName = book.Author != null ? $"{book.Author.FirstName} {book.Author.LastName}" : string.Empty
        };
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<BookDto>> CreateBook([FromBody] CreateBookDto dto)
    {
        var categoryExists = await _context.Categories.AnyAsync(c => c.Id == dto.CategoryId);
        if (!categoryExists)
            return BadRequest(new { message = "Category does not exist" });

        var authorExists = await _context.Authors.AnyAsync(a => a.Id == dto.AuthorId);
        if (!authorExists)
            return BadRequest(new { message = "Author does not exist" });

        var book = new Book
        {
            Title = dto.Title,
            Description = dto.Description,
            Price = dto.Price,
            StockQuantity = dto.StockQuantity,
            CoverImageUrl = dto.CoverImageUrl,
            CategoryId = dto.CategoryId,
            AuthorId = dto.AuthorId
        };

        _context.Books.Add(book);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetBook), new { id = book.Id }, dto);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateBook(int id, [FromBody] CreateBookDto dto)
    {
        var book = await _context.Books.FindAsync(id);
        if (book == null)
            return NotFound(new { message = "Book not found" });

        book.Title = dto.Title;
        book.Description = dto.Description;
        book.Price = dto.Price;
        book.StockQuantity = dto.StockQuantity;
        book.CoverImageUrl = dto.CoverImageUrl;
        book.CategoryId = dto.CategoryId;
        book.AuthorId = dto.AuthorId;

        await _context.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteBook(int id)
    {
        var book = await _context.Books.FindAsync(id);
        if (book == null)
            return NotFound(new { message = "Book not found" });

        _context.Books.Remove(book);
        await _context.SaveChangesAsync();
        return NoContent();
    }
}