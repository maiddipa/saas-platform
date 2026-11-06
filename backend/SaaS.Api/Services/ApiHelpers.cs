using Microsoft.EntityFrameworkCore;
using SaaS.Api.Data;
using SaaS.Api.Models;

namespace SaaS.Api.Services;

public static class ApiHelpers
{
    public static async Task<Company?> PublicCompany(AppDbContext db, string slug, CompanyType type) =>
        await db.Companies.AsNoTracking().FirstOrDefaultAsync(x => x.Slug == slug && x.Type == type && x.IsActive);

    public static async Task<Company?> AdminCompany(AppDbContext db, System.Security.Claims.ClaimsPrincipal user, CompanyType type)
    {
        var id = Security.CurrentCompanyId(user);
        if (id is null) return null;
        return await db.Companies.FirstOrDefaultAsync(x => x.Id == id && x.Type == type && x.IsActive);
    }

    public static bool ValidName(string? value, int max = 150) => !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max;
    public static bool ValidPrice(decimal value) => value >= 0 && value <= 999999.99m;
    public static bool ValidUrl(string? value) => string.IsNullOrWhiteSpace(value) ||
        (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && value.Length <= 2048);
}
