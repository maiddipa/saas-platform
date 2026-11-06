using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using SaaS.Api.Models;

namespace SaaS.Api.Services;

public static class Security
{
    public static string HashPassword(AppUser user, string password) => new PasswordHasher<AppUser>().HashPassword(user, password);
    public static bool CheckPassword(AppUser user, string password) => new PasswordHasher<AppUser>().VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
    public static string CreateToken(AppUser user, string secret)
    {
        var claims = new List<Claim> {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString())
        };
        if (user.CompanyId.HasValue) claims.Add(new Claim("company_id", user.CompanyId.Value.ToString()));
        var token = new JwtSecurityToken(
            claims: claims, expires: DateTime.UtcNow.AddHours(12),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
    public static Guid? CurrentCompanyId(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirst("company_id")?.Value, out var id) ? id : null;
}
