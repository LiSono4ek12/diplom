namespace diplom.Models;

public enum PaymentMethod
{
    Stripe,
    CashOnDelivery
}

public enum OrderStatus
{
    Pending,                 // Очікує онлайн-оплати (Stripe)
    Paid,                    // Оплачено онлайн (Stripe)
    AwaitingCashOnDelivery,  // Підтверджено (післяплата при отриманні)
    Shipped,
    Delivered,
    Cancelled,
    Expired
}

public class Order
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public ApplicationUser? User { get; set; }
    public DateTime OrderDate { get; set; }
    public decimal TotalAmount { get; set; }

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Stripe;
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public string ShippingAddress { get; set; } = string.Empty;

    public string? StripeSessionId { get; set; }
    public string? PaymentId { get; set; }
    public DateTime? PaymentExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }

    public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();
}