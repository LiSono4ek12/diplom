using diplom.Data;
using diplom.DTOs;
using diplom.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace diplom.Controllers;

[ApiController]
[Route("api/[controller]")]
public class NewsletterController : ControllerBase
{
    private readonly AppDbContext _context;

    public NewsletterController(AppDbContext context)
    {
        _context = context;
    }

    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe([FromBody] NewsletterDto dto)
    {
        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var existing = await _context.NewsletterSubscribers
            .FirstOrDefaultAsync(s => s.Email == normalizedEmail);

        if (existing != null)
        {
            if (existing.IsActive)
                return Ok(new { message = "Email is already subscribed" });

            existing.IsActive = true;
            existing.SubscribedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return Ok(new { message = "Subscription reactivated successfully" });
        }

        _context.NewsletterSubscribers.Add(new NewsletterSubscriber
        {
            Email = normalizedEmail,
            SubscribedAt = DateTime.UtcNow,
            IsActive = true
        });

        await _context.SaveChangesAsync();
        return Ok(new { message = "Subscribed to newsletter successfully" });
    }

    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe([FromBody] NewsletterDto dto)
    {
        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var existing = await _context.NewsletterSubscribers
            .FirstOrDefaultAsync(s => s.Email == normalizedEmail);

        if (existing == null || !existing.IsActive)
            return NotFound(new { message = "Active subscription not found" });

        existing.IsActive = false;
        await _context.SaveChangesAsync();

        return Ok(new { message = "Unsubscribed successfully" });
    }
}