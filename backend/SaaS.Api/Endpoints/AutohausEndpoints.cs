using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SaaS.Api.Data;
using SaaS.Api.Models;
using SaaS.Api.Services;

namespace SaaS.Api.Endpoints;

public static class AutohausEndpoints
{
    public record VehicleRequest(string Title, string Make, string Model, int Year, int MileageKm,
        string Fuel, string Transmission, int? PowerKw, decimal Price, string? Currency,
        string? Description, string? ImageUrl, bool IsPublished);
    public record PartRequest(string Name, string? Sku, string? Description, decimal Price,
        string? Currency, string? ImageUrl, int StockQuantity, bool IsActive = true);
    public record WorkshopServiceRequest(string Name, string? Description, int DurationMinutes,
        decimal? PriceFrom, bool IsDiagnostic, bool IsActive = true);
    public record CustomerRequest(string CustomerName, string CustomerPhone, string? CustomerEmail, string? Message);
    public record TestDriveRequest(Guid VehicleId, DateTime StartUtc, string CustomerName,
        string CustomerPhone, string? CustomerEmail, string? Message);
    public record WorkshopBookingRequest(DateTime StartUtc, string CustomerName,
        string CustomerPhone, string? CustomerEmail, string? Message);
    public record InquiryRequest(Guid? VehicleId, string Kind, string CustomerName,
        string CustomerPhone, string? CustomerEmail, string? Message);
    public record StatusRequest(string Status);

    public static void MapAutohausEndpoints(this WebApplication app)
    {
        var pub = app.MapGroup("/api/public/{slug}/autohaus").RequireRateLimiting("public-write");

        pub.MapGet("/vehicles", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Autohaus);
            return company is null ? Results.NotFound() : Results.Ok(await db.AutohausVehicles.AsNoTracking()
                .Where(x => x.CompanyId == company.Id && x.IsPublished).OrderByDescending(x => x.CreatedAtUtc).ToListAsync());
        });
        pub.MapGet("/vehicles/{id:guid}", async (string slug, Guid id, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Autohaus);
            if (company is null) return Results.NotFound();
            var vehicle = await db.AutohausVehicles.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id && x.IsPublished);
            return vehicle is null ? Results.NotFound() : Results.Ok(vehicle);
        });
        pub.MapGet("/parts", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Autohaus);
            return company is null ? Results.NotFound() : Results.Ok(await db.AutohausParts.AsNoTracking()
                .Where(x => x.CompanyId == company.Id && x.IsActive).OrderBy(x => x.Name).ToListAsync());
        });
        pub.MapGet("/workshop-services", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Autohaus);
            return company is null ? Results.NotFound() : Results.Ok(await db.AutohausWorkshopServices.AsNoTracking()
                .Where(x => x.CompanyId == company.Id && x.IsActive).OrderBy(x => x.Name).ToListAsync());
        });

        pub.MapPost("/test-drives", async (string slug, TestDriveRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Autohaus);
            if (company is null) return Results.NotFound();
            if (!ValidCustomer(req.CustomerName, req.CustomerPhone, req.CustomerEmail, req.Message)
                || req.StartUtc.Kind != DateTimeKind.Utc || req.StartUtc < DateTime.UtcNow.AddHours(1)
                || req.StartUtc > DateTime.UtcNow.AddDays(60))
                return Results.BadRequest(new { error = "Provjerite kontakt podatke i odabrani termin. Termin mora biti najmanje sat vremena unaprijed i unutar 60 dana." });
            var vehicle = await db.AutohausVehicles.FirstOrDefaultAsync(x =>
                x.Id == req.VehicleId && x.CompanyId == company.Id && x.IsPublished);
            if (vehicle is null) return Results.NotFound(new { error = "Vozilo nije dostupno." });
            var booking = await CreateBooking(db, company.Id, req.StartUtc, 45, "TestDrive",
                $"Probna vožnja: {vehicle.Title}", req.CustomerName, req.CustomerPhone,
                req.CustomerEmail, req.Message, vehicle.Id);
            if (booking is null) return Results.Conflict(new { error = "Termin je zauzet. Odaberite drugi termin." });
            return Results.Created($"/api/public/{slug}/autohaus/bookings/{booking.Id}",
                new { booking.Id, booking.Kind, booking.StartUtc, booking.EndUtc, booking.Status });
        });

        pub.MapPost("/workshop-bookings", async (string slug, WorkshopBookingRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Autohaus);
            if (company is null) return Results.NotFound();
            if (!ValidCustomer(req.CustomerName, req.CustomerPhone, req.CustomerEmail, req.Message)
                || req.StartUtc.Kind != DateTimeKind.Utc || req.StartUtc < DateTime.UtcNow.AddHours(1)
                || req.StartUtc > DateTime.UtcNow.AddDays(60))
                return Results.BadRequest(new { error = "Provjerite kontakt podatke i odabrani termin." });

            // Svaka prva rezervacija radionice je dijagnostika; trajanje podešava administrator.
            var diagnostic = await db.AutohausWorkshopServices.AsNoTracking().FirstOrDefaultAsync(x =>
                x.CompanyId == company.Id && x.IsDiagnostic && x.IsActive);
            var diagnosticDuration = diagnostic?.DurationMinutes ?? 60;
            var diagnosticName = diagnostic?.Name ?? "Početna dijagnostika";
            var booking = await CreateBooking(db, company.Id, req.StartUtc, diagnosticDuration, "Workshop",
                diagnosticName, req.CustomerName, req.CustomerPhone,
                req.CustomerEmail, req.Message, null);
            if (booking is null) return Results.Conflict(new { error = "Termin je zauzet. Odaberite drugi termin." });
            return Results.Created($"/api/public/{slug}/autohaus/bookings/{booking.Id}",
                new { booking.Id, booking.Kind, booking.ServiceName, booking.StartUtc, booking.EndUtc, booking.Status });
        });

        pub.MapPost("/inquiries", async (string slug, InquiryRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Autohaus);
            if (company is null) return Results.NotFound();
            if (!ValidCustomer(req.CustomerName, req.CustomerPhone, req.CustomerEmail, req.Message)
                || req.Kind is not ("Vehicle" or "Part" or "General"))
                return Results.BadRequest(new { error = "Neispravni podaci upita." });
            if (req.VehicleId.HasValue && !await db.AutohausVehicles.AnyAsync(x =>
                x.Id == req.VehicleId && x.CompanyId == company.Id))
                return Results.NotFound();
            var inquiry = new AutohausInquiry {
                CompanyId = company.Id, VehicleId = req.VehicleId, Kind = req.Kind,
                CustomerName = req.CustomerName.Trim(), CustomerPhone = req.CustomerPhone.Trim(),
                CustomerEmail = req.CustomerEmail?.Trim(), Message = req.Message?.Trim()
            };
            db.AutohausInquiries.Add(inquiry);
            await db.SaveChangesAsync();
            return Results.Created($"/api/public/{slug}/autohaus/inquiries/{inquiry.Id}",
                new { inquiry.Id, inquiry.Status, inquiry.CreatedAtUtc });
        });

        var admin = app.MapGroup("/api/admin/autohaus")
            .RequireAuthorization(p => p.RequireRole(nameof(UserRole.CompanyAdmin)));

        admin.MapGet("/identity", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            return company is null ? Results.Forbid() : Results.Ok(new { company.Id, company.Slug, company.Name, company.TimeZoneId });
        });

        admin.MapGet("/vehicles", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            return company is null ? Results.Forbid() : Results.Ok(await db.AutohausVehicles
                .Where(x => x.CompanyId == company.Id).OrderByDescending(x => x.CreatedAtUtc).ToListAsync());
        });
        admin.MapPost("/vehicles", async (HttpContext ctx, VehicleRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (!ValidVehicle(req)) return Results.BadRequest(new { error = "Provjerite podatke vozila, cijenu i HTTPS adresu fotografije." });
            var vehicle = new AutohausVehicle {
                CompanyId = company.Id, Title = req.Title.Trim(), Make = req.Make.Trim(), Model = req.Model.Trim(),
                Year = req.Year, MileageKm = req.MileageKm, Fuel = req.Fuel.Trim(), Transmission = req.Transmission.Trim(),
                PowerKw = req.PowerKw, Price = req.Price, Currency = NormalizeCurrency(req.Currency),
                Description = req.Description?.Trim() ?? "", ImageUrl = req.ImageUrl?.Trim(), IsPublished = req.IsPublished
            };
            db.AutohausVehicles.Add(vehicle);
            await db.SaveChangesAsync();
            return Results.Created($"/api/admin/autohaus/vehicles/{vehicle.Id}", vehicle);
        });
        admin.MapPut("/vehicles/{id:guid}", async (Guid id, HttpContext ctx, VehicleRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (!ValidVehicle(req)) return Results.BadRequest(new { error = "Neispravni podaci vozila." });
            var vehicle = await db.AutohausVehicles.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (vehicle is null) return Results.NotFound();
            vehicle.Title = req.Title.Trim(); vehicle.Make = req.Make.Trim(); vehicle.Model = req.Model.Trim();
            vehicle.Year = req.Year; vehicle.MileageKm = req.MileageKm; vehicle.Fuel = req.Fuel.Trim();
            vehicle.Transmission = req.Transmission.Trim(); vehicle.PowerKw = req.PowerKw; vehicle.Price = req.Price;
            vehicle.Currency = NormalizeCurrency(req.Currency); vehicle.Description = req.Description?.Trim() ?? "";
            vehicle.ImageUrl = req.ImageUrl?.Trim(); vehicle.IsPublished = req.IsPublished; vehicle.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(vehicle);
        });
        admin.MapDelete("/vehicles/{id:guid}", async (Guid id, HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            var vehicle = await db.AutohausVehicles.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (vehicle is null) return Results.NotFound();
            vehicle.IsPublished = false; vehicle.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapGet("/parts", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            return company is null ? Results.Forbid() : Results.Ok(await db.AutohausParts
                .Where(x => x.CompanyId == company.Id).OrderBy(x => x.Name).ToListAsync());
        });
        admin.MapPost("/parts", async (HttpContext ctx, PartRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (!ValidPart(req)) return Results.BadRequest(new { error = "Provjerite naziv, cijenu, stanje i URL slike." });
            var part = new AutohausPart {
                CompanyId = company.Id, Name = req.Name.Trim(), Sku = req.Sku?.Trim(),
                Description = req.Description?.Trim() ?? "", Price = req.Price, Currency = NormalizeCurrency(req.Currency),
                ImageUrl = req.ImageUrl?.Trim(), StockQuantity = req.StockQuantity, IsActive = req.IsActive
            };
            db.AutohausParts.Add(part); await db.SaveChangesAsync();
            return Results.Created($"/api/admin/autohaus/parts/{part.Id}", part);
        });
        admin.MapPut("/parts/{id:guid}", async (Guid id, HttpContext ctx, PartRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (!ValidPart(req)) return Results.BadRequest(new { error = "Neispravni podaci dijela." });
            var part = await db.AutohausParts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (part is null) return Results.NotFound();
            part.Name = req.Name.Trim(); part.Sku = req.Sku?.Trim(); part.Description = req.Description?.Trim() ?? "";
            part.Price = req.Price; part.Currency = NormalizeCurrency(req.Currency); part.ImageUrl = req.ImageUrl?.Trim();
            part.StockQuantity = req.StockQuantity; part.IsActive = req.IsActive;
            await db.SaveChangesAsync(); return Results.Ok(part);
        });
        admin.MapDelete("/parts/{id:guid}", async (Guid id, HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            var part = await db.AutohausParts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (part is null) return Results.NotFound();
            part.IsActive = false; await db.SaveChangesAsync(); return Results.NoContent();
        });

        admin.MapGet("/workshop-services", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            return company is null ? Results.Forbid() : Results.Ok(await db.AutohausWorkshopServices
                .Where(x => x.CompanyId == company.Id).OrderBy(x => x.Name).ToListAsync());
        });
        admin.MapPost("/workshop-services", async (HttpContext ctx, WorkshopServiceRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (!ValidWorkshopService(req)) return Results.BadRequest(new { error = "Provjerite naziv, trajanje i cijenu usluge." });
            var service = new AutohausWorkshopService {
                CompanyId = company.Id, Name = req.Name.Trim(), Description = req.Description?.Trim() ?? "",
                DurationMinutes = req.DurationMinutes, PriceFrom = req.PriceFrom, IsDiagnostic = req.IsDiagnostic,
                IsActive = req.IsActive
            };
            db.AutohausWorkshopServices.Add(service); await db.SaveChangesAsync();
            return Results.Created($"/api/admin/autohaus/workshop-services/{service.Id}", service);
        });
        admin.MapPut("/workshop-services/{id:guid}", async (Guid id, HttpContext ctx, WorkshopServiceRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (!ValidWorkshopService(req)) return Results.BadRequest(new { error = "Neispravni podaci usluge." });
            var service = await db.AutohausWorkshopServices.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (service is null) return Results.NotFound();
            service.Name = req.Name.Trim(); service.Description = req.Description?.Trim() ?? "";
            service.DurationMinutes = req.DurationMinutes; service.PriceFrom = req.PriceFrom;
            service.IsDiagnostic = req.IsDiagnostic; service.IsActive = req.IsActive;
            await db.SaveChangesAsync(); return Results.Ok(service);
        });
        admin.MapDelete("/workshop-services/{id:guid}", async (Guid id, HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            var service = await db.AutohausWorkshopServices.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (service is null) return Results.NotFound();
            service.IsActive = false; await db.SaveChangesAsync(); return Results.NoContent();
        });

        admin.MapGet("/bookings", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            return company is null ? Results.Forbid() : Results.Ok(await db.AutohausBookings.AsNoTracking()
                .Where(x => x.CompanyId == company.Id).OrderByDescending(x => x.StartUtc).Take(300).ToListAsync());
        });
        admin.MapPatch("/bookings/{id:guid}/status", async (Guid id, HttpContext ctx, StatusRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (req.Status is not ("Confirmed" or "Cancelled" or "Completed"))
                return Results.BadRequest(new { error = "Dozvoljeni statusi su Confirmed, Cancelled i Completed." });
            var booking = await db.AutohausBookings.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (booking is null) return Results.NotFound();
            booking.Status = req.Status; await db.SaveChangesAsync();
            return Results.Ok(booking);
        });
        admin.MapGet("/inquiries", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            return company is null ? Results.Forbid() : Results.Ok(await db.AutohausInquiries.AsNoTracking()
                .Where(x => x.CompanyId == company.Id).OrderByDescending(x => x.CreatedAtUtc).Take(300).ToListAsync());
        });
        admin.MapPatch("/inquiries/{id:guid}/status", async (Guid id, HttpContext ctx, StatusRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Autohaus);
            if (company is null) return Results.Forbid();
            if (req.Status is not ("New" or "Contacted" or "Closed"))
                return Results.BadRequest(new { error = "Dozvoljeni statusi su New, Contacted i Closed." });
            var inquiry = await db.AutohausInquiries.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company.Id);
            if (inquiry is null) return Results.NotFound();
            inquiry.Status = req.Status; await db.SaveChangesAsync();
            return Results.Ok(inquiry);
        });
    }

    private static bool ValidCustomer(string name, string phone, string? email, string? message) =>
        ApiHelpers.ValidName(name) && ApiHelpers.ValidName(phone, 40)
        && (string.IsNullOrWhiteSpace(email) || (email.Length <= 254 && System.Net.Mail.MailAddress.TryCreate(email, out _)))
        && (message?.Length ?? 0) <= 2000;

    private static bool ValidVehicle(VehicleRequest r) =>
        ApiHelpers.ValidName(r.Title, 180) && ApiHelpers.ValidName(r.Make, 80) && ApiHelpers.ValidName(r.Model, 100)
        && r.Year is >= 1950 and <= 2100 && r.MileageKm is >= 0 and <= 2_000_000
        && ApiHelpers.ValidName(r.Fuel, 40) && ApiHelpers.ValidName(r.Transmission, 40)
        && (!r.PowerKw.HasValue || r.PowerKw is > 0 and <= 2000)
        && ApiHelpers.ValidPrice(r.Price) && ValidCurrency(r.Currency) && ApiHelpers.ValidUrl(r.ImageUrl)
        && (r.Description?.Length ?? 0) <= 10000;

    private static bool ValidPart(PartRequest r) =>
        ApiHelpers.ValidName(r.Name, 180) && ApiHelpers.ValidPrice(r.Price) && ValidCurrency(r.Currency)
        && r.StockQuantity is >= 0 and <= 1_000_000 && ApiHelpers.ValidUrl(r.ImageUrl)
        && (r.Sku?.Length ?? 0) <= 80 && (r.Description?.Length ?? 0) <= 10000;

    private static bool ValidWorkshopService(WorkshopServiceRequest r) =>
        ApiHelpers.ValidName(r.Name, 160) && r.DurationMinutes is >= 15 and <= 600
        && (!r.PriceFrom.HasValue || ApiHelpers.ValidPrice(r.PriceFrom.Value))
        && (r.Description?.Length ?? 0) <= 2000;

    private static bool ValidCurrency(string? currency) => string.IsNullOrWhiteSpace(currency) || System.Text.RegularExpressions.Regex.IsMatch(currency, "^[A-Za-z]{3}$");\n\n    private static string NormalizeCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? "BAM" : currency.Trim().ToUpperInvariant();

    private static async Task<AutohausBooking?> CreateBooking(AppDbContext db, Guid companyId,
        DateTime startUtc, int durationMinutes, string kind, string serviceName,
        string customerName, string customerPhone, string? customerEmail, string? message, Guid? vehicleId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var lockKey = BitConverter.ToInt64(companyId.ToByteArray(), 0);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey})");
        var endUtc = startUtc.AddMinutes(durationMinutes);
        var conflict = await db.AutohausBookings.AnyAsync(x => x.CompanyId == companyId
            && x.Status != "Cancelled" && x.StartUtc < endUtc && x.EndUtc > startUtc);
        if (conflict) return null;
        var booking = new AutohausBooking {
            CompanyId = companyId, VehicleId = vehicleId, Kind = kind, ServiceName = serviceName,
            StartUtc = startUtc, EndUtc = endUtc, CustomerName = customerName.Trim(),
            CustomerPhone = customerPhone.Trim(), CustomerEmail = customerEmail?.Trim(), Message = message?.Trim()
        };
        db.AutohausBookings.Add(booking);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return booking;
    }
}