namespace diplom.DTOs;

public class CartItemDto
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int Quantity { get; set; }
    public decimal TotalPrice => Price * Quantity;
}

public class AddToCartDto
{
    public int BookId { get; set; }
    public int Quantity { get; set; } = 1;
}

public class UpdateCartQuantityDto
{
    public int Quantity { get; set; }
}

public class CheckoutDto
{
    public int? SavedAddressId { get; set; }
    public string? ShippingAddress { get; set; }
    public string PaymentMethod { get; set; } = "Stripe"; // "Stripe" або "CashOnDelivery"
}

public class ConfirmStripePaymentDto
{
    public string? SessionId { get; set; }
}

public class StockShortageDto
{
    public int BookId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public int RequestedQuantity { get; set; }
    public int AvailableStock { get; set; }
}

public class OrderItemDto
{
    public int BookId { get; set; }
    public string BookTitle { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice => UnitPrice * Quantity;
}

public class OrderDto
{
    public int Id { get; set; }
    public DateTime OrderDate { get; set; }
    public decimal TotalAmount { get; set; }
    public string PaymentMethod { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string ShippingAddress { get; set; } = string.Empty;
    public string? StripeSessionId { get; set; }
    public string? PaymentId { get; set; }
    public DateTime? PaymentExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public List<OrderItemDto> Items { get; set; } = new();
}