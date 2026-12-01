using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SaaS.Api.Data;
using SaaS.Api.Endpoints;
using SaaS.Api.Models;
using SaaS.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Postavite ConnectionStrings__Default za PostgreSQL.");
var jwtSecret = builder.Configuration["Jwt:Secret"];
if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
    throw new InvalidOperationException("Postavite Jwt__Secret (najmanje 32 bajta).");

builder.Services.AddHttpClient();
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters {
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
        ValidateIssuer = false, ValidateAudience = false, ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30), RoleClaimType = System.Security.Claims.ClaimTypes.Role
    };
});
builder.Services.AddAuthorization();
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(origins).AllowAnyMethod().AllowAnyHeader()));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 15, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
    options.AddPolicy("public-write", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 100, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
});

var app = builder.Build();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "SaaS API" }));
app.MapAuthEndpoints();
app.MapShopEndpoints();
app.MapBookingEndpoints();

// Za MVP automatski kreira šemu. Pri prelasku na produkciju: EF migracije prije prve šeme.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    await ShopSchema.EnsureAsync(db);
    var email = builder.Configuration["Seed:SuperAdminEmail"]?.Trim().ToLowerInvariant();
    var password = builder.Configuration["Seed:SuperAdminPassword"];
    if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password))
    {
        if (password.Length < 12) throw new InvalidOperationException("Super Admin lozinka mora imati najmanje 12 znakova.");
        if (!await db.Users.AnyAsync(u => u.Role == UserRole.SuperAdmin))
        {
            var owner = new AppUser { Email = email, PasswordHash = "", Role = UserRole.SuperAdmin };
            owner.PasswordHash = Security.HashPassword(owner, password);
            db.Users.Add(owner);
            await db.SaveChangesAsync();
            app.Logger.LogInformation("Kreiran Super Admin: {Email}", email);
        }
    }
    else if (!await db.Users.AnyAsync(u => u.Role == UserRole.SuperAdmin))
        app.Logger.LogWarning("Nema Super Admin korisnika! Postavite Seed__SuperAdminEmail i Seed__SuperAdminPassword.");
}
app.Run();
