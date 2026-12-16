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
public class AddressesController : ControllerBase
{
    private readonly AppDbContext _context;

    public AddressesController(AppDbContext context)
    {
        _context = context;
    }

    private bool TryGetUserId(out Guid userId)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(userIdStr, out userId);
    }

    private static UserAddressDto MapToDto(UserAddress a) => new()
    {
        Id = a.Id,
        Title = a.Title,
        RecipientName = a.RecipientName,
        Phone = a.Phone,
        City = a.City,
        StreetAddress = a.StreetAddress,
        PostalCode = a.PostalCode,
        IsDefault = a.IsDefault,
        FormattedAddress = a.ToFormattedSnapshot()
    };

    [HttpGet]
    public async Task<ActionResult<IEnumerable<UserAddressDto>>> GetMyAddresses()
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var addresses = await _context.UserAddresses
            .AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.IsDefault)
            .ThenByDescending(a => a.Id)
            .ToListAsync();

        return Ok(addresses.Select(MapToDto));
    }

    [HttpPost]
    public async Task<ActionResult<UserAddressDto>> CreateAddress([FromBody] UpsertUserAddressDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var existingAddresses = await _context.UserAddresses
            .Where(a => a.UserId == userId)
            .ToListAsync();

        var makeDefault = dto.IsDefault || !existingAddresses.Any();
        if (makeDefault)
        {
            foreach (var addr in existingAddresses)
                addr.IsDefault = false;
        }

        var address = new UserAddress
        {
            UserId = userId,
            Title = dto.Title.Trim(),
            RecipientName = dto.RecipientName.Trim(),
            Phone = dto.Phone.Trim(),
            City = dto.City.Trim(),
            StreetAddress = dto.StreetAddress.Trim(),
            PostalCode = string.IsNullOrWhiteSpace(dto.PostalCode) ? null : dto.PostalCode.Trim(),
            IsDefault = makeDefault
        };

        _context.UserAddresses.Add(address);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetMyAddresses), new { id = address.Id }, MapToDto(address));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<UserAddressDto>> UpdateAddress(int id, [FromBody] UpsertUserAddressDto dto)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var address = await _context.UserAddresses
            .FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId);

        if (address == null)
            return NotFound(new { message = "Адресу не знайдено" });

        if (dto.IsDefault && !address.IsDefault)
        {
            var otherDefaults = await _context.UserAddresses
                .Where(a => a.UserId == userId && a.Id != id && a.IsDefault)
                .ToListAsync();

            foreach (var other in otherDefaults)
                other.IsDefault = false;
        }

        address.Title = dto.Title.Trim();
        address.RecipientName = dto.RecipientName.Trim();
        address.Phone = dto.Phone.Trim();
        address.City = dto.City.Trim();
        address.StreetAddress = dto.StreetAddress.Trim();
        address.PostalCode = string.IsNullOrWhiteSpace(dto.PostalCode) ? null : dto.PostalCode.Trim();
        address.IsDefault = dto.IsDefault || address.IsDefault;

        // Зміна адреси в кабінеті змінює лише таблицю UserAddresses;
        // у старих замовленнях залишається незмінний текстовий знімок Order.ShippingAddress
        await _context.SaveChangesAsync();

        return Ok(MapToDto(address));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteAddress(int id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var address = await _context.UserAddresses
            .FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId);

        if (address == null)
            return NotFound(new { message = "Адресу не знайдено" });

        var wasDefault = address.IsDefault;
        _context.UserAddresses.Remove(address);
        await _context.SaveChangesAsync();

        if (wasDefault)
        {
            var nextAddress = await _context.UserAddresses
                .Where(a => a.UserId == userId)
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync();

            if (nextAddress != null)
            {
                nextAddress.IsDefault = true;
                await _context.SaveChangesAsync();
            }
        }

        return NoContent();
    }

    [HttpPatch("{id:int}/default")]
    [HttpPost("{id:int}/default")]
    public async Task<ActionResult<UserAddressDto>> SetDefaultAddress(int id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var addresses = await _context.UserAddresses
            .Where(a => a.UserId == userId)
            .ToListAsync();

        var target = addresses.FirstOrDefault(a => a.Id == id);
        if (target == null)
            return NotFound(new { message = "Адресу не знайдено" });

        foreach (var addr in addresses)
            addr.IsDefault = addr.Id == id;

        await _context.SaveChangesAsync();

        return Ok(MapToDto(target));
    }
}