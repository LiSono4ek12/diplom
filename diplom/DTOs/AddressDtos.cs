using System.ComponentModel.DataAnnotations;

namespace diplom.DTOs;

public class UserAddressDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string RecipientName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string StreetAddress { get; set; } = string.Empty;
    public string? PostalCode { get; set; }
    public bool IsDefault { get; set; }
    public string FormattedAddress { get; set; } = string.Empty;
}

public class UpsertUserAddressDto
{
    [Required]
    [MaxLength(60)]
    public string Title { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    public string RecipientName { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    public string Phone { get; set; } = string.Empty;

    [Required]
    [MaxLength(80)]
    public string City { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string StreetAddress { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? PostalCode { get; set; }

    public bool IsDefault { get; set; }
}