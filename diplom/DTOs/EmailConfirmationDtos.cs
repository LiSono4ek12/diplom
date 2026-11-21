namespace diplom.DTOs;

public class ConfirmEmailDto
{
    public string Email { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
}

public class ResendConfirmationDto
{
    public string Email { get; set; } = string.Empty;
}