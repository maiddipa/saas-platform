using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using SaaS.Api.Data;
using SaaS.Api.Models;
using SaaS.Api.Services;

namespace SaaS.Api.Endpoints;

public static class ShopEndpoints
{
    public record ProductRequest(string Name, string? Description, decimal Price, string? ImageUrl, bool IsActive = true);
    public record OrderLineRequest(Guid ProductId, int Quantity);
    public record OrderRequest(string CustomerName, string CustomerPhone, string Address, string? Note, List<OrderLineRequest> Items);
    public record OrderStatusRequest(OrderStatus Status);

    public static void MapShopEndpoints(this WebApplication app)
    {
        var pub = app.MapGroup("/api/public/{slug}/shop").RequireRateLimiting("public-write");
        pub.MapGet("/products", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Shop);
            if (company is null) return Results.NotFound();
            return Results.Ok(await db.Products.AsNoTracking().Where(x => x.CompanyId == company.Id && x.IsActive).OrderBy(x => x.Name).ToListAsync());
        });
        pub.MapPost("/orders", async (string slug, OrderRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Shop);
            if (company is null) return Results.NotFound();
            if (!ApiHelpers.ValidName(req.CustomerName) || !ApiHelpers.ValidName(req.CustomerPhone, 40) || !ApiHelpers.ValidName(req.Address, 500)
                || (req.Note?.Length ?? 0) > 2000 || req.Items is null || req.Items.Count is < 1 or > 50 || req.Items.Any(i => i.Quantity is < 1 or > 99))
                return Results.BadRequest(new { error = "Neispravni podaci za narudžbu." });
            var combined = req.Items.GroupBy(i => i.ProductId).Select(g => new OrderLineRequest(g.Key, g.Sum(x => x.Quantity))).ToList();
            if (combined.Any(i => i.Quantity > 99)) return Results.BadRequest(new { error = "Prevelika količina proizvoda." });
            var ids = combined.Select(i => i.ProductId).ToArray();
            var products = await db.Products.Where(p => p.CompanyId == company.Id && p.IsActive && ids.Contains(p.Id)).ToListAsync();
            if (products.Count != combined.Count) return Results.BadRequest(new { error = "Neki proizvodi nisu dostupni." });
            var order = new ShopOrder { CompanyId = company.Id, CustomerName = req.CustomerName.Trim(), CustomerPhone = req.CustomerPhone.Trim(), Address = req.Address.Trim(), Note = req.Note?.Trim() };
            foreach (var line in combined)
            {
                var product = products.Single(p => p.Id == line.ProductId);
                order.Items.Add(new ShopOrderItem { CompanyId = company.Id, ProductId = product.Id, ProductName = product.Name, UnitPrice = product.Price, Quantity = line.Quantity });
            }
            order.Total = order.Items.Sum(i => i.UnitPrice * i.Quantity);
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            return Results.Created($"/api/public/{slug}/shop/orders/{order.Id}", new { order.Id, order.Total, order.Status, Message = "Narudžba je zaprimljena. Plaćanje pouzećem." });
        });

        var admin = app.MapGroup("/api/admin/shop").RequireAuthorization(p => p.RequireRole(nameof(UserRole.CompanyAdmin)));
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
            var product = new ShopProduct { CompanyId = company.Id, Name = req.Name.Trim(), Description = req.Description?.Trim() ?? "", Price = req.Price, ImageUrl = req.ImageUrl?.Trim(), IsActive = req.IsActive };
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
            product.Price = req.Price; product.ImageUrl = req.ImageUrl?.Trim(); product.IsActive = req.IsActive;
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
        admin.MapPatch("/orders/{id:guid}/status", async (Guid id, HttpContext ctx, OrderStatusRequest req, AppDbContext db) =>
        {
            var company = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Shop);
            if (company is null) return Results.Forbid();
            if (!Enum.IsDefined(req.Status)) return Results.BadRequest();
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == company.Id);
            if (order is null) return Results.NotFound();
            order.Status = req.Status;
            await db.SaveChangesAsync();
            return Results.Ok(order);
        });
    }
    private static bool ValidProduct(ProductRequest req) =>
        ApiHelpers.ValidName(req.Name, 180) && (req.Description?.Length ?? 0) <= 4000 && ApiHelpers.ValidPrice(req.Price) && ApiHelpers.ValidUrl(req.ImageUrl);
}
