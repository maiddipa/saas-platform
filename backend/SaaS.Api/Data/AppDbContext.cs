using Microsoft.EntityFrameworkCore;
using SaaS.Api.Models;

namespace SaaS.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<CompanyEmailSettings> CompanyEmailSettings => Set<CompanyEmailSettings>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<CompanyEmailDeliveryLog> CompanyEmailDeliveryLogs => Set<CompanyEmailDeliveryLog>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<ShopSettings> ShopSettings => Set<ShopSettings>();
    public DbSet<ShopProduct> Products => Set<ShopProduct>();
    public DbSet<ShopOrder> Orders => Set<ShopOrder>();
    public DbSet<ShopOrderItem> OrderItems => Set<ShopOrderItem>();
    public DbSet<BookingService> Services => Set<BookingService>();
    public DbSet<BookingEmployee> Employees => Set<BookingEmployee>();
    public DbSet<BookingWorkingHour> WorkingHours => Set<BookingWorkingHour>();
    public DbSet<BookingTimeOff> TimeOff => Set<BookingTimeOff>();
    public DbSet<BookingAppointment> Appointments => Set<BookingAppointment>();
    public DbSet<AutohausVehicle> AutohausVehicles => Set<AutohausVehicle>();
    public DbSet<AutohausPart> AutohausParts => Set<AutohausPart>();
    public DbSet<AutohausWorkshopService> AutohausWorkshopServices => Set<AutohausWorkshopService>();
    public DbSet<AutohausBooking> AutohausBookings => Set<AutohausBooking>();
    public DbSet<AutohausInquiry> AutohausInquiries => Set<AutohausInquiry>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<CompanyEmailSettings>().HasKey(x => x.CompanyId);
        b.Entity<EmailTemplate>().HasKey(x => new { x.CompanyId, x.TemplateType });
        b.Entity<CompanyEmailSettings>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId);
        b.Entity<EmailTemplate>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId);
        b.Entity<CompanyEmailDeliveryLog>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId);
        b.Entity<CompanyEmailDeliveryLog>().HasIndex(x => new { x.CompanyId, x.CreatedAt });
        b.Entity<Company>().HasIndex(x => x.Slug).IsUnique();
        b.Entity<AppUser>().HasIndex(x => x.Email).IsUnique();
        b.Entity<AppUser>().HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ShopProduct>().HasIndex(x => new { x.CompanyId, x.IsActive });
        b.Entity<ShopProduct>().Property(x => x.Price).HasPrecision(12, 2);
        b.Entity<ShopOrder>().Property(x => x.ShippingPrice).HasPrecision(12, 2);
        b.Entity<ShopSettings>().HasIndex(x => x.CompanyId).IsUnique();
        b.Entity<ShopSettings>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ShopSettings>().Property(x => x.ShippingPrice).HasPrecision(10, 2);
        b.Entity<ShopSettings>().Property(x => x.FreeShippingFrom).HasPrecision(10, 2);
        b.Entity<ShopSettings>().Property(x => x.MinimumOrderAmount).HasPrecision(10, 2);
        b.Entity<ShopOrder>().Property(x => x.Total).HasPrecision(12, 2);
        b.Entity<ShopOrder>().HasMany(x => x.Items).WithOne(x => x.ShopOrder).HasForeignKey(x => x.ShopOrderId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ShopOrderItem>().Property(x => x.UnitPrice).HasPrecision(12, 2);
        b.Entity<ShopOrder>().HasIndex(x => new { x.CompanyId, x.CreatedAtUtc });
        b.Entity<BookingService>().Property(x => x.Price).HasPrecision(12, 2);
        b.Entity<BookingWorkingHour>().HasIndex(x => new { x.CompanyId, x.EmployeeId, x.DayOfWeek });
        b.Entity<BookingTimeOff>().HasIndex(x => new { x.CompanyId, x.EmployeeId, x.StartUtc });
        b.Entity<BookingAppointment>().Property<string>("MeetingLocation").HasMaxLength(300).IsRequired(false);
        b.Entity<BookingAppointment>().HasIndex(x => new { x.CompanyId, x.EmployeeId, x.StartUtc });
        b.Entity<ShopOrderItem>().HasIndex(x => x.CompanyId);
        b.Entity<BookingService>().HasIndex(x => x.CompanyId);
        b.Entity<BookingEmployee>().HasIndex(x => x.CompanyId);
        b.Entity<AutohausVehicle>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutohausPart>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutohausWorkshopService>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutohausBooking>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutohausInquiry>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutohausVehicle>().HasIndex(x => new { x.CompanyId, x.IsPublished });
        b.Entity<AutohausVehicle>().Property(x => x.Price).HasPrecision(12, 2);
        b.Entity<AutohausPart>().HasIndex(x => new { x.CompanyId, x.IsActive });
        b.Entity<AutohausPart>().Property(x => x.Price).HasPrecision(12, 2);
        b.Entity<AutohausWorkshopService>().HasIndex(x => new { x.CompanyId, x.IsActive });
        b.Entity<AutohausWorkshopService>().Property(x => x.PriceFrom).HasPrecision(12, 2);
        b.Entity<AutohausBooking>().HasIndex(x => new { x.CompanyId, x.StartUtc, x.Status });
        b.Entity<AutohausInquiry>().HasIndex(x => new { x.CompanyId, x.CreatedAtUtc });
        b.Entity<Company>().Property(x => x.Type).HasConversion<string>();
        b.Entity<AppUser>().Property(x => x.Role).HasConversion<string>();
        b.Entity<ShopOrder>().Property(x => x.Status).HasConversion<string>();
        b.Entity<BookingAppointment>().Property(x => x.Status).HasConversion<string>();
    }
}
