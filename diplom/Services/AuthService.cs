using Api.DTOs;
using Api.Repositories;
using diplom.Data;
using diplom.DTOs;
using diplom.Models;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace diplom.Services;

public class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IEmailService _emailService;
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;

    public AuthService(
        IUserRepository userRepository,
        IJwtTokenService jwtTokenService,
        IEmailService emailService,
        AppDbContext context,
        IConfiguration configuration)
    {
        _userRepository = userRepository;
        _jwtTokenService = jwtTokenService;
        _emailService = emailService;
        _context = context;
        _configuration = configuration;
    }

    public async Task<bool> RegisterAsync(RegisterDto dto)
    {
        var existingUser = await _userRepository.GetByEmailAsync(dto.Email);
        if (existingUser != null)
            return false;

        var confirmationToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        var user = new ApplicationUser
        {
            Email = dto.Email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
            Role = "User",
            EmailConfirmed = false,
            EmailConfirmationToken = confirmationToken,
            EmailConfirmationTokenExpiry = DateTime.UtcNow.AddHours(24)
        };

        await _userRepository.AddAsync(user);

        var frontendUrl = _configuration["FrontendUrl"]?.TrimEnd('/');
        var confirmLink = $"{frontendUrl}/confirm-email?email={Uri.EscapeDataString(user.Email)}&token={confirmationToken}";

        await _emailService.SendEmailAsync(
            user.Email,
            "Confirm your email",
            $"Please confirm your account by clicking this link: <a href=\"{confirmLink}\">Confirm Email</a>");

        return true;
    }

    public async Task<AuthResponseDto?> LoginAsync(LoginDto dto)
    {
        var user = await _userRepository.GetByEmailAsync(dto.Email);
        if (user == null || !BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
            return null;

        if (!user.EmailConfirmed)
            throw new UnauthorizedAccessException("Email is not confirmed");

        var (accessToken, expiration) = _jwtTokenService.GenerateAccessToken(user);
        var refreshToken = _jwtTokenService.GenerateRefreshToken();

        user.RefreshToken = refreshToken;
        user.RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(7);
        await _userRepository.UpdateAsync(user);

        return new AuthResponseDto(accessToken, refreshToken, expiration);
    }

    public async Task<bool> ConfirmEmailAsync(string email, string token)
    {
        var user = await _userRepository.GetByEmailAsync(email);
        if (user == null || user.EmailConfirmed)
            return false;

        if (user.EmailConfirmationToken != token || user.EmailConfirmationTokenExpiry <= DateTime.UtcNow)
            return false;

        user.EmailConfirmed = true;
        user.EmailConfirmationToken = null;
        user.EmailConfirmationTokenExpiry = null;

        await _userRepository.UpdateAsync(user);
        return true;
    }

    public async Task<bool> ResendConfirmationAsync(string email)
    {
        var user = await _userRepository.GetByEmailAsync(email);
        if (user == null)
            return true;

        if (user.EmailConfirmed)
            return false;

        var confirmationToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        user.EmailConfirmationToken = confirmationToken;
        user.EmailConfirmationTokenExpiry = DateTime.UtcNow.AddHours(24);

        await _userRepository.UpdateAsync(user);

        var frontendUrl = _configuration["FrontendUrl"]?.TrimEnd('/');
        var confirmLink = $"{frontendUrl}/confirm-email?email={Uri.EscapeDataString(user.Email)}&token={confirmationToken}";

        await _emailService.SendEmailAsync(
            user.Email,
            "Confirm your email",
            $"Please confirm your account by clicking this link: <a href=\"{confirmLink}\">Confirm Email</a>");

        return true;
    }

    public async Task<AuthResponseDto?> RefreshTokenAsync(RefreshTokenDto dto)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.RefreshToken == dto.RefreshToken);
        if (user == null || user.RefreshTokenExpiryTime <= DateTime.UtcNow)
            return null;

        var (newAccessToken, expiration) = _jwtTokenService.GenerateAccessToken(user);
        var newRefreshToken = _jwtTokenService.GenerateRefreshToken();

        user.RefreshToken = newRefreshToken;
        user.RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(7);
        await _userRepository.UpdateAsync(user);

        return new AuthResponseDto(newAccessToken, newRefreshToken, expiration);
    }

    public async Task<bool> LogoutAsync(Guid userId)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user == null)
            return false;

        user.RefreshToken = null;
        user.RefreshTokenExpiryTime = null;
        await _userRepository.UpdateAsync(user);
        return true;
    }

    public async Task<bool> ForgotPasswordAsync(ForgotPasswordDto dto)
    {
        var user = await _userRepository.GetByEmailAsync(dto.Email);
        if (user == null)
            return true;

        var resetToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        user.PasswordResetToken = resetToken;
        user.ResetTokenExpiryTime = DateTime.UtcNow.AddHours(1);

        await _userRepository.UpdateAsync(user);

        var frontendUrl = _configuration["FrontendUrl"]?.TrimEnd('/');
        var resetLink = $"{frontendUrl}/reset-password?email={Uri.EscapeDataString(user.Email)}&token={resetToken}";

        await _emailService.SendEmailAsync(
            user.Email,
            "Password Reset",
            $"Reset your password using this link: <a href=\"{resetLink}\">Reset Password</a>");

        return true;
    }

    public async Task<bool> ResetPasswordAsync(ResetPasswordDto dto)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u =>
            u.PasswordResetToken == dto.Token &&
            u.ResetTokenExpiryTime > DateTime.UtcNow);

        if (user == null)
            return false;

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
        user.PasswordResetToken = null;
        user.ResetTokenExpiryTime = null;
        user.RefreshToken = null;
        user.RefreshTokenExpiryTime = null;

        await _userRepository.UpdateAsync(user);
        return true;
    }
}