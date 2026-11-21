using System.ComponentModel.DataAnnotations;

namespace diplom.DTOs;

public class NewsletterDto
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;
}