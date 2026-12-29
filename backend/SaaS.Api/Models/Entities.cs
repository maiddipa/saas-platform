namespace SaaS.Api.Models;

public enum CompanyType { Shop, Booking, Autohaus }
public enum UserRole { SuperAdmin, CompanyAdmin }
public enum OrderStatus { New, Shipped, Completed, Cancelled }
public enum AppointmentStatus { Pending, Confirmed, Cancelled }

public sealed class Company
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public CompanyType Type { get; set; }
    public string? Domain { get; set; }
    public string TimeZoneId { get; set; } = "Europe/Sarajevo";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public UserRole Role { get; set; }
    public Guid? CompanyId { get; set; }
    public Company? Company { get; set; }
}

public sealed class ShopProduct
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public required string Name { get; set; }
    public string Description { get; set; } = "";
    public decimal Price { get; set; }
    public string? ImageUrl { get; set; }
    public string? CloudinaryPublicId { get; set; }
    public int? WeightGrams { get; set; }
    public int? VolumeMl { get; set; }
    public string? Ingredients { get; set; }
    public string? Allergens { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ShopOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public required string CustomerName { get; set; }
    public required string CustomerPhone { get; set; }
    public required string Address { get; set; }
    public string? Note { get; set; }
    public string? CustomerEmail { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public decimal ShippingPrice { get; set; }
    public DateOnly? EstimatedDeliveryDate { get; set; }
    public DateTime? ShippedAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }
    public string? TrackingNumber { get; set; }
    public decimal Total { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.New;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ShopOrderItem> Items { get; set; } = [];
}

public sealed class ShopOrderItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ShopOrderId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ShopOrder? ShopOrder { get; set; }
    public Guid ProductId { get; set; }
    public required string ProductName { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class BookingService
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public required string Name { get; set; }
    public int DurationMinutes { get; set; } = 30;
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class BookingEmployee
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
}

// DayOfWeek: pon=1, uto=2, ..., ned=0 (.NET DayOfWeek).
public sealed class BookingWorkingHour
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}

public sealed class BookingTimeOff
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
}

public sealed class BookingAppointment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid ServiceId { get; set; }
    public required string CustomerName { get; set; }
    public required string CustomerPhone { get; set; }
    public string? CustomerEmail { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Pending;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ShopSettings
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public required string ShopName { get; set; }
    public string? ShopEmail { get; set; }
    public string Currency { get; set; } = "BAM";
    public decimal? ShippingPrice { get; set; }
    public decimal? FreeShippingFrom { get; set; }
    public decimal? MinimumOrderAmount { get; set; } = 0;
    public int? DeliveryDaysMin { get; set; } = 2;
    public int? DeliveryDaysMax { get; set; } = 5;
    public bool CashOnDelivery { get; set; } = true;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
