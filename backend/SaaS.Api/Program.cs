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
var origins = (builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? []).Concat(new[] { "https://maiddipa.de", "https://www.maiddipa.de", "https://maid-dipa-website.pages.dev", "https://maid-dipa-website.onrender.com", "https://butteria.ba", "https://www.butteria.ba", "https://butteria-web.pages.dev", "https://alternativa-web.onrender.com", "https://butteria-web.onrender.com", "https://butteria.onrender.com", "https://autohaus-ziga.onrender.com", "https://autohaus-ziga.onrender.com" }).Distinct().ToArray();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(origins).AllowAnyMethod().AllowAnyHeader()));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("email-test", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 5, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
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
app.MapEmailEndpoints();
app.MapBookingEndpoints();
app.MapAutohausEndpoints();
app.MapAlternativaMedia();

// Za MVP automatski kreira šemu. Pri prelasku na produkciju: EF migracije prije prve šeme.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    await ShopSchema.EnsureAsync(db);
    await db.Database.ExecuteSqlRawAsync("""ALTER TABLE public."Appointments" ADD COLUMN IF NOT EXISTS "MeetingLocation" varchar(300);""");
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS public."AutohausVehicles" (
          "Id" uuid PRIMARY KEY, "CompanyId" uuid NOT NULL REFERENCES public."Companies"("Id") ON DELETE CASCADE,
          "Title" varchar(180) NOT NULL, "Make" varchar(80) NOT NULL, "Model" varchar(100) NOT NULL,
          "Year" integer NOT NULL, "MileageKm" integer NOT NULL DEFAULT 0, "Fuel" varchar(40) NOT NULL,
          "Transmission" varchar(40) NOT NULL, "PowerKw" integer, "Price" numeric(12,2) NOT NULL,
          "Currency" varchar(3) NOT NULL DEFAULT 'BAM', "Description" text NOT NULL DEFAULT '',
          "ImageUrl" varchar(2048), "IsPublished" boolean NOT NULL DEFAULT false,
          "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(), "UpdatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_AutohausVehicles_CompanyId_IsPublished" ON public."AutohausVehicles" ("CompanyId","IsPublished");
        CREATE TABLE IF NOT EXISTS public."AutohausParts" (
          "Id" uuid PRIMARY KEY, "CompanyId" uuid NOT NULL REFERENCES public."Companies"("Id") ON DELETE CASCADE,
          "Name" varchar(180) NOT NULL, "Sku" varchar(80), "Description" text NOT NULL DEFAULT '',
          "Price" numeric(12,2) NOT NULL, "Currency" varchar(3) NOT NULL DEFAULT 'BAM',
          "ImageUrl" varchar(2048), "StockQuantity" integer NOT NULL DEFAULT 0,
          "IsActive" boolean NOT NULL DEFAULT true, "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_AutohausParts_CompanyId_IsActive" ON public."AutohausParts" ("CompanyId","IsActive");
        CREATE TABLE IF NOT EXISTS public."AutohausWorkshopServices" (
          "Id" uuid PRIMARY KEY, "CompanyId" uuid NOT NULL REFERENCES public."Companies"("Id") ON DELETE CASCADE,
          "Name" varchar(160) NOT NULL, "Description" varchar(2000) NOT NULL DEFAULT '',
          "DurationMinutes" integer NOT NULL DEFAULT 60, "PriceFrom" numeric(12,2),
          "IsDiagnostic" boolean NOT NULL DEFAULT false, "IsActive" boolean NOT NULL DEFAULT true
        );
        CREATE INDEX IF NOT EXISTS "IX_AutohausWorkshopServices_CompanyId_IsActive" ON public."AutohausWorkshopServices" ("CompanyId","IsActive");
        CREATE TABLE IF NOT EXISTS public."AutohausBookings" (
          "Id" uuid PRIMARY KEY, "CompanyId" uuid NOT NULL REFERENCES public."Companies"("Id") ON DELETE CASCADE,
          "VehicleId" uuid REFERENCES public."AutohausVehicles"("Id") ON DELETE SET NULL,
          "Kind" varchar(24) NOT NULL, "ServiceName" varchar(160) NOT NULL,
          "StartUtc" timestamptz NOT NULL, "EndUtc" timestamptz NOT NULL,
          "CustomerName" varchar(150) NOT NULL, "CustomerPhone" varchar(40) NOT NULL,
          "CustomerEmail" varchar(254), "Message" varchar(2000),
          "Status" varchar(24) NOT NULL DEFAULT 'Pending', "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_AutohausBookings_CompanyId_StartUtc_Status" ON public."AutohausBookings" ("CompanyId","StartUtc","Status");
        CREATE TABLE IF NOT EXISTS public."AutohausInquiries" (
          "Id" uuid PRIMARY KEY, "CompanyId" uuid NOT NULL REFERENCES public."Companies"("Id") ON DELETE CASCADE,
          "VehicleId" uuid REFERENCES public."AutohausVehicles"("Id") ON DELETE SET NULL,
          "Kind" varchar(24) NOT NULL, "CustomerName" varchar(150) NOT NULL,
          "CustomerPhone" varchar(40) NOT NULL, "CustomerEmail" varchar(254),
          "Message" varchar(2000), "Status" varchar(24) NOT NULL DEFAULT 'New',
          "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_AutohausInquiries_CompanyId_CreatedAtUtc" ON public."AutohausInquiries" ("CompanyId","CreatedAtUtc");
        """);
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS public."CompanyEmailSettings" (
            "CompanyId" uuid PRIMARY KEY REFERENCES public."Companies" ("Id") ON DELETE CASCADE,
            "SenderEmail" varchar(254) NOT NULL,
            "SenderName" varchar(150) NOT NULL,
            "ReplyToEmail" varchar(254),
            "AdminEmail" varchar(254),
            "IsEnabled" boolean NOT NULL DEFAULT false,
            "UpdatedAt" timestamptz NOT NULL DEFAULT now()
        );
        
        CREATE TABLE IF NOT EXISTS public."EmailTemplates" (
            "CompanyId" uuid NOT NULL REFERENCES public."Companies" ("Id") ON DELETE CASCADE,
            "TemplateType" varchar(50) NOT NULL,
            "Subject" varchar(250) NOT NULL,
            "BodyText" text NOT NULL,
            "LogoUrl" varchar(2048),
            "PrimaryColor" varchar(7) NOT NULL DEFAULT '#304c37',
            "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY ("CompanyId", "TemplateType")
        );
        
        CREATE TABLE IF NOT EXISTS public."CompanyEmailDeliveryLogs" (
            "Id" uuid PRIMARY KEY,
            "CompanyId" uuid NOT NULL REFERENCES public."Companies" ("Id") ON DELETE CASCADE,
            "TemplateType" varchar(50) NOT NULL,
            "Accepted" boolean NOT NULL,
            "Result" varchar(100) NOT NULL,
            "CreatedAt" timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_CompanyEmailDeliveryLogs_CompanyId_CreatedAt"
        ON public."CompanyEmailDeliveryLogs" ("CompanyId", "CreatedAt");
        """);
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

    // Idempotent Autohaus tenant and company-admin bootstrap.
    var autohausSlug = builder.Configuration["Seed:AutohausCompanySlug"]?.Trim().ToLowerInvariant();
    var autohausName = builder.Configuration["Seed:AutohausCompanyName"]?.Trim();
    var autohausAdminEmail = builder.Configuration["Seed:AutohausAdminEmail"]?.Trim().ToLowerInvariant();
    var autohausAdminPassword = builder.Configuration["Seed:AutohausAdminPassword"];
    if (!string.IsNullOrWhiteSpace(autohausSlug) ||
        !string.IsNullOrWhiteSpace(autohausAdminEmail) ||
        !string.IsNullOrWhiteSpace(autohausAdminPassword))
    {
        if (string.IsNullOrWhiteSpace(autohausSlug) ||
            string.IsNullOrWhiteSpace(autohausName) ||
            string.IsNullOrWhiteSpace(autohausAdminEmail) ||
            string.IsNullOrWhiteSpace(autohausAdminPassword))
            throw new InvalidOperationException("Za Autohaus seed postavite Seed__AutohausCompanySlug, Seed__AutohausCompanyName, Seed__AutohausAdminEmail i Seed__AutohausAdminPassword.");
        if (autohausAdminPassword.Length < 12)
            throw new InvalidOperationException("Lozinka Autohaus administratora mora imati najmanje 12 znakova.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(autohausSlug, "^[a-z0-9]+(?:-[a-z0-9]+)*$"))
            throw new InvalidOperationException("Seed__AutohausCompanySlug nije ispravan.");
        if (!System.Net.Mail.MailAddress.TryCreate(autohausAdminEmail, out _))
            throw new InvalidOperationException("Seed__AutohausAdminEmail nije ispravna email adresa.");

        var autohausCompany = await db.Companies.FirstOrDefaultAsync(c => c.Slug == autohausSlug);
        if (autohausCompany is null)
        {
            autohausCompany = new Company {
                Name = autohausName, Slug = autohausSlug, Type = CompanyType.Autohaus,
                TimeZoneId = "Europe/Berlin"
            };
            db.Companies.Add(autohausCompany);
            await db.SaveChangesAsync();
            app.Logger.LogInformation("Kreiran Autohaus tenant: {Slug}", autohausSlug);
        }
        else if (autohausCompany.Type != CompanyType.Autohaus)
            throw new InvalidOperationException("Postojeći tenant sa zadanim slugom nije tipa Autohaus.");

        if (!await db.AutohausWorkshopServices.AnyAsync(s => s.CompanyId == autohausCompany.Id && s.IsDiagnostic))
        {
            db.AutohausWorkshopServices.Add(new AutohausWorkshopService {
                CompanyId = autohausCompany.Id, Name = "Početna dijagnostika",
                Description = "Obavezni prvi pregled vozila prije procjene potrebnih radova.",
                DurationMinutes = 60, IsDiagnostic = true, IsActive = true
            });
        }

        var existingAdmin = await db.Users.FirstOrDefaultAsync(u => u.Email == autohausAdminEmail);
        if (existingAdmin is null)
        {
            var autohausAdmin = new AppUser {
                Email = autohausAdminEmail, PasswordHash = "",
                CompanyId = autohausCompany.Id, Role = UserRole.CompanyAdmin
            };
            autohausAdmin.PasswordHash = Security.HashPassword(autohausAdmin, autohausAdminPassword);
            db.Users.Add(autohausAdmin);
            app.Logger.LogInformation("Kreiran Autohaus administrator za {Slug}: {Email}", autohausSlug, autohausAdminEmail);
        }
        else if (existingAdmin.CompanyId != autohausCompany.Id || existingAdmin.Role != UserRole.CompanyAdmin)
            throw new InvalidOperationException("Email Autohaus administratora već pripada drugom korisniku ili tenant-u.");
        await db.SaveChangesAsync();
    }
}
app.Run();
