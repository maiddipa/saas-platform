using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using SaaS.Api.Data;
using SaaS.Api.Models;
using SaaS.Api.Services;

namespace SaaS.Api.Endpoints;

public static class ShopEndpoints
{
    public record ProductRequest(string Name, string? Description, decimal Price, string? ImageUrl, bool IsActive = true, int? WeightGrams = null, string? Ingredients = null, string? Allergens = null, int? VolumeMl = null);
    public record OrderLineRequest(Guid ProductId, int Quantity);
    public record OrderRequest(string CustomerName, string CustomerPhone, string Address, string? Note, List<OrderLineRequest> Items, string? CustomerEmail = null, string? City = null, string? PostalCode = null);
    public record OrderStatusRequest(OrderStatus Status, DateOnly? EstimatedDeliveryDate = null, string? TrackingNumber = null);
    public record SettingsRequest(string ShopName, string? ShopEmail, decimal ShippingPrice, decimal? FreeShippingFrom, decimal MinimumOrderAmount = 0, int DeliveryDaysMin = 2, int DeliveryDaysMax = 5, bool IsActive = true);

    public static void MapShopEndpoints(this WebApplication app)
    {
        var pub = app.MapGroup("/api/public/{slug}/shop").RequireRateLimiting("public-write");
        pub.MapGet("/products", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Shop);
            if (company is null) return Results.NotFound();
            return Results.Ok(await db.Products.AsNoTracking().Where(x => x.CompanyId == company.Id && x.IsActive).OrderBy(x => x.Name).ToListAsync());
        });
        pub.MapGet("/settings", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Shop);
            if (company is null) return Results.NotFound();
            var settings = await db.ShopSettings.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == company.Id);
            return settings is null ? Results.NotFound() : Results.Ok(new { settings.ShopName, settings.Currency, settings.ShippingPrice, settings.FreeShippingFrom, settings.MinimumOrderAmount, settings.DeliveryDaysMin, settings.DeliveryDaysMax, settings.CashOnDelivery, settings.IsActive });
        });
        pub.MapPost("/orders", async (string slug, OrderRequest req, AppDbContext db, IConfiguration config, IHttpClientFactory clients, ILoggerFactory loggerFactory) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Shop);
            if (company is null) return Results.NotFound();
            if (!ApiHelpers.ValidName(req.CustomerName) || !ApiHelpers.ValidName(req.CustomerPhone, 40) || !ApiHelpers.ValidName(req.Address, 500)
                || (req.Note?.Length ?? 0) > 2000 || req.Items is null || req.Items.Count is < 1 or > 50 || req.Items.Any(i => i.Quantity is < 1 or > 99))
                return Results.BadRequest(new { error = "Neispravni podaci za narudžbu." });
            var settings = await db.ShopSettings.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == company.Id);
            var requiresEmail = settings is not null || company.Slug.Equals("butteria", StringComparison.OrdinalIgnoreCase) || company.Slug.Equals("manup", StringComparison.OrdinalIgnoreCase);
            if (requiresEmail && (settings is null || !settings.IsActive || !settings.CashOnDelivery || settings.ShippingPrice is null))
                return Results.Conflict(new { error = "Webshop još nije spreman za narudžbe." });
            if ((requiresEmail || !string.IsNullOrWhiteSpace(req.CustomerEmail)) && !ShopEmail.ValidEmail(req.CustomerEmail))
                return Results.BadRequest(new { error = "Unesite ispravnu email adresu." });
            if ((requiresEmail && (!ApiHelpers.ValidName(req.City, 100) || !ApiHelpers.ValidName(req.PostalCode, 20)))
                || (req.City?.Length ?? 0) > 100 || (req.PostalCode?.Length ?? 0) > 20)
                return Results.BadRequest(new { error = "Provjerite grad i poštanski broj." });
            var combined = req.Items.GroupBy(i => i.ProductId).Select(g => new OrderLineRequest(g.Key, g.Sum(x => x.Quantity))).ToList();
            if (combined.Any(i => i.Quantity > 99)) return Results.BadRequest(new { error = "Prevelika količina proizvoda." });
            var ids = combined.Select(i => i.ProductId).ToArray();
            var products = await db.Products.Where(p => p.CompanyId == company.Id && p.IsActive && ids.Contains(p.Id)).ToListAsync();
            if (products.Count != combined.Count) return Results.BadRequest(new { error = "Neki proizvodi nisu dostupni." });
            var order = new ShopOrder { CompanyId = company.Id, CustomerName = req.CustomerName.Trim(), CustomerPhone = req.CustomerPhone.Trim(), Address = req.Address.Trim(), Note = req.Note?.Trim(), CustomerEmail = req.CustomerEmail?.Trim(), City = req.City?.Trim(), PostalCode = req.PostalCode?.Trim() };
            foreach (var line in combined)
            {
                var product = products.Single(p => p.Id == line.ProductId);
                order.Items.Add(new ShopOrderItem { CompanyId = company.Id, ProductId = product.Id, ProductName = product.Name, UnitPrice = product.Price, Quantity = line.Quantity });
            }
            var subtotal = order.Items.Sum(i => i.UnitPrice * i.Quantity);
            if (subtotal < (settings?.MinimumOrderAmount ?? 0))
                return Results.BadRequest(new { error = "Minimalni iznos narudžbe nije dostignut." });
            order.ShippingPrice = settings?.FreeShippingFrom is decimal threshold && subtotal >= threshold ? 0 : settings?.ShippingPrice ?? 0;
            order.Total = subtotal + order.ShippingPrice;
            if (settings is not null)
                order.EstimatedDeliveryDate = ShopEmail.LocalToday(company).AddDays(settings.DeliveryDaysMax ?? 5);
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            var emailData = TenantEmail.OrderData(company, order);
            var emailSent = await TenantEmail.SendAsync(db, config, clients, loggerFactory.CreateLogger("TenantEmail"), company, "OrderConfirmed", order.CustomerEmail, emailData)
                ?? await ShopEmail.SendAsync(config, clients, loggerFactory.CreateLogger("ShopEmail"), company, order, false);
            await TenantEmail.SendAsync(db, config, clients, loggerFactory.CreateLogger("TenantEmail"), company, "OrderAdmin", null, emailData);
            return Results.Created($"/api/public/{slug}/shop/orders/{order.Id}", new { order.Id, order.Total, order.ShippingPrice, order.Status, order.EstimatedDeliveryDate, EmailSent = emailSent, Message = "Narudžba je zaprimljena. Plaćanje pouzećem." });
        });

        var admin = app.MapGroup("/api/admin/shop").RequireAuthorization(p => p.RequireRole(nameof(UserRole.CompanyAdmin)));
        admin.MapGet("/identity", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            return company is null ? Results.Forbid() : Results.Ok(new { company.Id, company.Slug, company.Name });
        });
        admin.MapGet("/settings", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            var settings = await db.ShopSettings.SingleOrDefaultAsync(x => x.CompanyId == company.Id);
            return settings is null ? Results.NotFound() : Results.Ok(settings);
        });
        admin.MapPut("/settings", async (HttpContext ctx, SettingsRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            if (!ApiHelpers.ValidName(req.ShopName, 200) || (!string.IsNullOrWhiteSpace(req.ShopEmail) && !ShopEmail.ValidEmail(req.ShopEmail))
                || !ApiHelpers.ValidPrice(req.ShippingPrice) || !ApiHelpers.ValidPrice(req.MinimumOrderAmount)
                || (req.FreeShippingFrom is decimal free && !ApiHelpers.ValidPrice(free))
                || req.DeliveryDaysMin < 1 || req.DeliveryDaysMax < req.DeliveryDaysMin || req.DeliveryDaysMax > 60)
                return Results.BadRequest(new { error = "Neispravne postavke webshopa." });
            var settings = await db.ShopSettings.SingleOrDefaultAsync(x => x.CompanyId == company.Id);
            if (settings is null)
            {
                settings = new ShopSettings { CompanyId = company.Id, ShopName = req.ShopName.Trim() };
                db.ShopSettings.Add(settings);
            }
            settings.ShopName = req.ShopName.Trim(); settings.ShopEmail = req.ShopEmail?.Trim();
            settings.ShippingPrice = req.ShippingPrice; settings.FreeShippingFrom = req.FreeShippingFrom;
            settings.MinimumOrderAmount = req.MinimumOrderAmount; settings.DeliveryDaysMin = req.DeliveryDaysMin;
            settings.DeliveryDaysMax = req.DeliveryDaysMax; settings.IsActive = req.IsActive; settings.CashOnDelivery = true;
            settings.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(settings);
        });
        admin.MapPost("/products/{id:guid}/image", async (Guid id, HttpContext ctx, IFormFile file, AppDbContext db, IConfiguration config, IHttpClientFactory clients, ILoggerFactory loggerFactory) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            var product = await db.Products.SingleOrDefaultAsync(p => p.Id == id && p.CompanyId == company.Id);
            if (product is null) return Results.NotFound();
            if (file.Length is <= 0 or > 5_000_000 || file.ContentType is not ("image/jpeg" or "image/png" or "image/webp"))
                return Results.BadRequest(new { error = "Dozvoljene su JPG, PNG i WebP slike do 5 MB." });
            var uploaded = await ShopImage.UploadAsync(config, clients, loggerFactory.CreateLogger("ShopImage"), company.Id, file);
            if (uploaded is null) return Results.Problem("Slika nije učitana. Provjerite Cloudinary postavke.", statusCode: 502);
            product.ImageUrl = uploaded.Value.Url; product.CloudinaryPublicId = uploaded.Value.PublicId;
            await db.SaveChangesAsync();
            return Results.Ok(product);
        }).DisableAntiforgery();
        admin.MapGet("/products", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            return company is null ? Results.Forbid() : Results.Ok(await db.Products.Where(p => p.CompanyId == company.Id).OrderBy(p => p.Name).ToListAsync());
        });
        admin.MapPost("/products", async (HttpContext ctx, ProductRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            if (!ValidProduct(req)) return Results.BadRequest(new { error = "Provjerite naziv, cijenu i HTTPS adresu slike." });
            var product = new ShopProduct { CompanyId = company.Id, Name = req.Name.Trim(), Description = req.Description?.Trim() ?? "", Price = req.Price, ImageUrl = req.ImageUrl?.Trim(), IsActive = req.IsActive, WeightGrams = req.WeightGrams, VolumeMl = req.VolumeMl, Ingredients = req.Ingredients?.Trim(), Allergens = req.Allergens?.Trim() };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            return Results.Created($"/api/admin/shop/products/{product.Id}", product);
        });
        admin.MapPut("/products/{id:guid}", async (Guid id, HttpContext ctx, ProductRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            if (!ValidProduct(req)) return Results.BadRequest(new { error = "Neispravni podaci proizvoda." });
            var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == company.Id);
            if (product is null) return Results.NotFound();
            product.Name = req.Name.Trim(); product.Description = req.Description?.Trim() ?? "";
            product.Price = req.Price; product.IsActive = req.IsActive;
            if (req.ImageUrl?.Trim() != product.ImageUrl) product.CloudinaryPublicId = null;
            product.ImageUrl = req.ImageUrl?.Trim();
            if (req.WeightGrams.HasValue) product.WeightGrams = req.WeightGrams;
            if (req.VolumeMl.HasValue || company.Slug.Equals("manup", StringComparison.OrdinalIgnoreCase)) product.VolumeMl = req.VolumeMl;
            if (req.Ingredients is not null) product.Ingredients = req.Ingredients.Trim();
            if (req.Allergens is not null) product.Allergens = req.Allergens.Trim();
            await db.SaveChangesAsync();
            return Results.Ok(product);
        });
        admin.MapDelete("/products/{id:guid}", async (Guid id, HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == company.Id);
            if (product is null) return Results.NotFound();
            product.IsActive = false; // Soft-delete čuva istoriju narudžbi.
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        admin.MapGet("/orders", async (HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            return company is null ? Results.Forbid() : Results.Ok(await db.Orders.AsNoTracking().Include(x => x.Items).Where(o => o.CompanyId == company.Id).OrderByDescending(o => o.CreatedAtUtc).Take(200).ToListAsync());
        });
        admin.MapGet("/sales-report", async (DateOnly from, DateOnly to, string group, HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            if (to < from || to == DateOnly.MaxValue || group is not ("week" or "month" or "year")) return Results.BadRequest("Invalid date range or grouping.");
            var tz = TimeZoneInfo.FindSystemTimeZoneById(company.TimeZoneId);
            var start = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), tz);
            var end = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
            var orders = await db.Orders.AsNoTracking().Where(o => o.CompanyId == company.Id && o.CreatedAtUtc >= start && o.CreatedAtUtc < end)
                .Select(o => new { o.CreatedAtUtc, o.Status, o.Total, o.ShippingPrice }).ToListAsync();
            var rows = orders.GroupBy(o => {
                var d = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(o.CreatedAtUtc, DateTimeKind.Utc), tz);
                return group == "week" ? $"{System.Globalization.ISOWeek.GetYear(d):D4}-W{System.Globalization.ISOWeek.GetWeekOfYear(d):D2}" : group == "month" ? d.ToString("yyyy-MM") : d.ToString("yyyy");
            }).OrderBy(g => g.Key).Select(g => new {
                period = g.Key, orders = g.Count(), completed = g.Count(o => o.Status == OrderStatus.Completed),
                cancelled = g.Count(o => o.Status == OrderStatus.Cancelled),
                pending = g.Count(o => o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled),
                revenue = g.Where(o => o.Status == OrderStatus.Completed).Sum(o => o.Total - o.ShippingPrice),
                shipping = g.Where(o => o.Status == OrderStatus.Completed).Sum(o => o.ShippingPrice),
                pendingValue = g.Where(o => o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled).Sum(o => o.Total - o.ShippingPrice)
            }).ToList();
            return Results.Ok(rows);
        });
        admin.MapGet("/orders/{id:guid}", async (Guid id, HttpContext ctx, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            var order = await db.Orders.AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == id && o.CompanyId == company.Id);
            return order is null ? Results.NotFound() : Results.Ok(order);
        });
        admin.MapPost("/orders/{id:guid}/resend-email", async (Guid id, HttpContext ctx, AppDbContext db, IConfiguration config, IHttpClientFactory clients, ILoggerFactory loggerFactory) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            var order = await db.Orders.AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == id && o.CompanyId == company.Id);
            if (order is null) return Results.NotFound();
            if (order.Status is not (OrderStatus.New or OrderStatus.Shipped)) return Results.Conflict();
            var sent = await TenantEmail.SendAsync(db, config, clients, loggerFactory.CreateLogger("TenantEmail"), company, order.Status == OrderStatus.Shipped ? "OrderShipped" : "OrderConfirmed", order.CustomerEmail, TenantEmail.OrderData(company,order))
                ?? await ShopEmail.SendAsync(config, clients, loggerFactory.CreateLogger("ShopEmail"), company, order, order.Status == OrderStatus.Shipped);
            return sent ? Results.Ok(new { emailSent = true }) : Results.Problem("Email nije poslan.", statusCode: 502);
        });
        admin.MapPatch("/orders/{id:guid}/status", async (Guid id, HttpContext ctx, OrderStatusRequest req, AppDbContext db, IConfiguration config, IHttpClientFactory clients, ILoggerFactory loggerFactory) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            if (!Enum.IsDefined(req.Status)) return Results.BadRequest();
            var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == company.Id);
            if (order is null) return Results.NotFound();
            if ((req.TrackingNumber?.Length ?? 0) > 200) return Results.BadRequest();
            var previousStatus = order.Status;
            var newlyShipped = req.Status == OrderStatus.Shipped && order.Status != OrderStatus.Shipped;
            if (req.Status == OrderStatus.Shipped)
            {
                if (order.Status is OrderStatus.Completed or OrderStatus.Cancelled) return Results.Conflict();
                var settings = await db.ShopSettings.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == company.Id);
                var today = ShopEmail.LocalToday(company);
                if (req.EstimatedDeliveryDate is DateOnly date && date < today)
                    return Results.BadRequest(new { error = "Datum dostave ne može biti u prošlosti." });
                order.EstimatedDeliveryDate = req.EstimatedDeliveryDate ?? (newlyShipped ? today.AddDays(settings?.DeliveryDaysMax ?? 5) : order.EstimatedDeliveryDate);
                order.ShippedAtUtc ??= DateTime.UtcNow;
                if (req.TrackingNumber is not null) order.TrackingNumber = req.TrackingNumber.Trim();
            }
            if (req.Status == OrderStatus.Completed) order.DeliveredAtUtc ??= DateTime.UtcNow;
            order.Status = req.Status;
            await db.SaveChangesAsync();
            if (previousStatus != req.Status)
            {
                var kind = req.Status switch { OrderStatus.Shipped => "OrderShipped", OrderStatus.Completed => "OrderCompleted", OrderStatus.Cancelled => "OrderCancelled", _ => null };
                if (kind is not null)
                {
                    var sent = await TenantEmail.SendAsync(db, config, clients, loggerFactory.CreateLogger("TenantEmail"), company, kind, order.CustomerEmail, TenantEmail.OrderData(company,order));
                    if (sent is null && newlyShipped)
                        await ShopEmail.SendAsync(config, clients, loggerFactory.CreateLogger("ShopEmail"), company, order, true);
                }
            }
            return Results.Ok(order);
        });
    }
    private static bool ValidProduct(ProductRequest req) =>
        ApiHelpers.ValidName(req.Name, 180) && (req.Description?.Length ?? 0) <= 4000 && ApiHelpers.ValidPrice(req.Price) && ApiHelpers.ValidUrl(req.ImageUrl) && (req.WeightGrams is null or > 0) && (req.VolumeMl is null or > 0) && (req.Ingredients?.Length ?? 0) <= 4000 && (req.Allergens?.Length ?? 0) <= 2000;
}
