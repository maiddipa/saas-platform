using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SaaS.Api.Data;
using SaaS.Api.Models;
using SaaS.Api.Services;

namespace SaaS.Api.Endpoints;

public static class AuthEndpoints
{
    public record LoginRequest(string Email, string Password);
    public record CompanyRequest(string Name, string Slug, CompanyType Type, string? Domain, string? TimeZoneId);
    public record UserRequest(string Email, string Password);

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/login", async (LoginRequest req, AppDbContext db, IConfiguration config) =>
        {
            var email = req.Email.Trim().ToLowerInvariant();
            var user = await db.Users.FirstOrDefaultAsync(x => x.Email == email);
            if (user is null || !Security.CheckPassword(user, req.Password))
                return Results.Problem("Pogrešan email ili lozinka.", statusCode: 401);
            if (user.CompanyId.HasValue && !await db.Companies.AnyAsync(c => c.Id == user.CompanyId && c.IsActive))
                return Results.Problem("Firma nije aktivna.", statusCode: 403);
            return Results.Ok(new { token = Security.CreateToken(user, config["Jwt:Secret"]!), email = user.Email, role = user.Role, companyId = user.CompanyId });
        }).RequireRateLimiting("auth");
        auth.MapGet("/me", async (HttpContext ctx, AppDbContext db) =>
        {
            var id = Guid.Parse(ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
            if (user is null) return Results.Unauthorized();
            return Results.Ok(new { email = user.Email, role = user.Role, companyId = user.CompanyId });
        }).RequireAuthorization();

        var admin = app.MapGroup("/api/superadmin").RequireAuthorization(p => p.RequireRole(nameof(UserRole.SuperAdmin)));
        admin.MapGet("/overview", async (AppDbContext db) => Results.Ok(new
        {
            companies = await db.Companies.CountAsync(),
            active = await db.Companies.CountAsync(x => x.IsActive),
            shops = await db.Companies.CountAsync(x => x.Type == CompanyType.Shop),
            bookings = await db.Companies.CountAsync(x => x.Type == CompanyType.Booking),
            autohaus = await db.Companies.CountAsync(x => x.Type == CompanyType.Autohaus)
        }));
        admin.MapGet("/companies", async (AppDbContext db) => Results.Ok(await db.Companies.OrderByDescending(c => c.CreatedAtUtc).ToListAsync()));
        admin.MapPost("/companies", async (CompanyRequest req, AppDbContext db) =>
        {
            if (!Enum.IsDefined(req.Type)) return Results.BadRequest(new { error = "Nepoznati tip firme." });
            var slug = req.Slug.Trim().ToLowerInvariant();
            if (!ApiHelpers.ValidName(req.Name) || !System.Text.RegularExpressions.Regex.IsMatch(slug, "^[a-z0-9]+(?:-[a-z0-9]+)*$") || slug.Length > 80)
                return Results.BadRequest(new { error = "Naziv ili slug nisu ispravni." });
            if (!string.IsNullOrWhiteSpace(req.Domain) && req.Domain.Length > 255) return Results.BadRequest(new { error = "Domena je preduga." });
            var tz = string.IsNullOrWhiteSpace(req.TimeZoneId) ? "Europe/Sarajevo" : req.TimeZoneId;
            try { _ = TimeZoneInfo.FindSystemTimeZoneById(tz); }
            catch { return Results.BadRequest(new { error = "Nepoznata vremenska zona." }); }
            if (await db.Companies.AnyAsync(c => c.Slug == slug)) return Results.Conflict(new { error = "Slug već postoji." });
            var company = new Company { Name = req.Name.Trim(), Slug = slug, Type = req.Type, Domain = req.Domain?.Trim(), TimeZoneId = tz };
            db.Companies.Add(company);
            if (company.Type == CompanyType.Autohaus)
            {
                db.AutohausWorkshopServices.Add(new AutohausWorkshopService {
                    CompanyId = company.Id, Name = "Početna dijagnostika",
                    Description = "Obavezni prvi pregled vozila prije procjene potrebnih radova.",
                    DurationMinutes = 60, IsDiagnostic = true, IsActive = true
                });
            }
            await db.SaveChangesAsync();
            return Results.Created($"/api/superadmin/companies/{company.Id}", company);
        });
        admin.MapPatch("/companies/{id:guid}/status", async (Guid id, StatusRequest req, AppDbContext db) =>
        {
            var company = await db.Companies.FindAsync(id);
            if (company is null) return Results.NotFound();
            company.IsActive = req.IsActive;
            await db.SaveChangesAsync();
            return Results.Ok(company);
        });
        admin.MapGet("/companies/{id:guid}/admins", async (Guid id, AppDbContext db) =>
        {
            if (!await db.Companies.AnyAsync(c => c.Id == id)) return Results.NotFound();
            var users = await db.Users.AsNoTracking()
                .Where(u => u.CompanyId == id && u.Role == UserRole.CompanyAdmin)
                .OrderBy(u => u.Email)
                .Select(u => new { u.Id, u.Email, u.CompanyId })
                .ToListAsync();
            return Results.Ok(users);
        });
        admin.MapPatch("/companies/{id:guid}/admins/{userId:guid}", async (Guid id, Guid userId, EditAdminRequest req, AppDbContext db) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u =>
                u.Id == userId && u.CompanyId == id && u.Role == UserRole.CompanyAdmin);
            if (user is null) return Results.NotFound();
            var email = req.Email?.Trim().ToLowerInvariant() ?? "";
            if (email.Length > 254 || !System.Net.Mail.MailAddress.TryCreate(email, out _))
                return Results.BadRequest(new { error = "Unesite ispravnu email adresu." });
            if (await db.Users.AnyAsync(u => u.Email == email && u.Id != userId))
                return Results.Conflict(new { error = "Email već koristi drugi korisnik." });
            if (req.Password is { Length: > 0 and < 12 })
                return Results.BadRequest(new { error = "Nova lozinka mora imati najmanje 12 znakova." });
            user.Email = email;
            if (!string.IsNullOrEmpty(req.Password))
                user.PasswordHash = Security.HashPassword(user, req.Password);
            await db.SaveChangesAsync();
            return Results.Ok(new { user.Id, user.Email, user.CompanyId });
        });
        admin.MapPost("/companies/{id:guid}/admins", async (Guid id, UserRequest req, AppDbContext db) =>
        {
            if (!await db.Companies.AnyAsync(c => c.Id == id)) return Results.NotFound();
            var email = req.Email.Trim().ToLowerInvariant();
            if (!System.Net.Mail.MailAddress.TryCreate(email, out _) || email.Length > 254 || req.Password.Length < 12)
                return Results.BadRequest(new { error = "Email mora biti ispravan, a lozinka imati najmanje 12 znakova." });
            if (await db.Users.AnyAsync(u => u.Email == email)) return Results.Conflict(new { error = "Korisnik već postoji." });
            var user = new AppUser { Email = email, PasswordHash = "", CompanyId = id, Role = UserRole.CompanyAdmin };
            user.PasswordHash = Security.HashPassword(user, req.Password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return Results.Created($"/api/superadmin/companies/{id}/admins", new { user.Id, user.Email, user.CompanyId });
        });
    }
    public record EditAdminRequest(string Email, string? Password);
    public record StatusRequest(bool IsActive);
}
