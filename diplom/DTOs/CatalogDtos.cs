using System.ComponentModel.DataAnnotations;

namespace diplom.DTOs;

public class CategoryDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class CreateCategoryDto
{
    [Required]
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class AuthorDto
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public Guid? UserId { get; set; }
}

public class CreateAuthorDto
{
    [Required]
    public string FirstName { get; set; } = string.Empty;
    [Required]
    public string LastName { get; set; } = string.Empty;
    public string? Bio { get; set; }
}

public class BookDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int StockQuantity { get; set; }
    public string? CoverImageUrl { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public int AuthorId { get; set; }
    public string AuthorFullName { get; set; } = string.Empty;
    public Guid? AuthorUserId { get; set; }
}

public class CreateBookDto
{
    [Required]
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    [Range(0.01, 1000000)]
    public decimal Price { get; set; }
    [Range(0, 100000)]
    public int StockQuantity { get; set; }
    public string? CoverImageUrl { get; set; }
    [Required]
    public int CategoryId { get; set; }
    public int? AuthorId { get; set; }
}