namespace diplom.Models;

public class UserAddress
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public ApplicationUser? User { get; set; }

    public string Title { get; set; } = string.Empty;         // Наприклад: "Дім", "Офіс", "Нова Пошта №5"
    public string RecipientName { get; set; } = string.Empty; // ПІБ отримувача
    public string Phone { get; set; } = string.Empty;         // Телефон отримувача
    public string City { get; set; } = string.Empty;          // Місто
    public string StreetAddress { get; set; } = string.Empty; // Вулиця, будинок, кв. або відділення
    public string? PostalCode { get; set; }                   // Поштовий індекс
    public bool IsDefault { get; set; }                       // Типова адреса

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string ToFormattedSnapshot()
    {
        var postal = string.IsNullOrWhiteSpace(PostalCode) ? string.Empty : $", {PostalCode.Trim()}";
        return $"{City.Trim()}, {StreetAddress.Trim()}{postal} (Отримувач: {RecipientName.Trim()}, тел.: {Phone.Trim()})";
    }
}