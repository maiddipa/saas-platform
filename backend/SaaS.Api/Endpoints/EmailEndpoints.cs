using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using SaaS.Api.Data;
using SaaS.Api.Models;
using SaaS.Api.Services;

namespace SaaS.Api.Endpoints;
public static class EmailEndpoints
{
    public record SettingsRequest(string SenderEmail,string SenderName,string? ReplyToEmail,string? AdminEmail,bool IsEnabled);
    public record TemplateRequest(string Subject,string BodyText,string? LogoUrl,string PrimaryColor);
    public record TestRequest(string TemplateType);
    static Task<Company?> Own(AppDbContext db,HttpContext ctx) => db.Companies.SingleOrDefaultAsync(c=>c.Id==Security.CurrentCompanyId(ctx.User)&&c.IsActive);
    public static void MapEmailEndpoints(this WebApplication app)
    {
        var super=app.MapGroup("/api/superadmin/companies/{id:guid}/email").RequireAuthorization(p=>p.RequireRole(nameof(UserRole.SuperAdmin)));
        super.MapGet("/settings",async(Guid id,AppDbContext db)=> {
            if(!await db.Companies.AnyAsync(c=>c.Id==id))return Results.NotFound();
            return Results.Ok(await db.CompanyEmailSettings.AsNoTracking().SingleOrDefaultAsync(s=>s.CompanyId==id)??new CompanyEmailSettings{CompanyId=id});
        });
        super.MapPut("/settings",async(Guid id,SettingsRequest req,AppDbContext db)=>{
            if(!await db.Companies.AnyAsync(c=>c.Id==id))return Results.NotFound();
            if(!ShopEmail.ValidEmail(req.SenderEmail)||!ApiHelpers.ValidName(req.SenderName,150)||req.SenderName.Any(char.IsControl)
                ||(!string.IsNullOrWhiteSpace(req.ReplyToEmail)&&!ShopEmail.ValidEmail(req.ReplyToEmail))
                ||(!string.IsNullOrWhiteSpace(req.AdminEmail)&&!ShopEmail.ValidEmail(req.AdminEmail)))
                return Results.BadRequest(new {error="Provjerite email adrese i naziv pošiljaoca."});
            var s=await db.CompanyEmailSettings.SingleOrDefaultAsync(x=>x.CompanyId==id);
            if(s is null){s=new CompanyEmailSettings{CompanyId=id};db.CompanyEmailSettings.Add(s);}
            s.SenderEmail=req.SenderEmail.Trim();s.SenderName=req.SenderName.Trim();s.ReplyToEmail=req.ReplyToEmail?.Trim();s.AdminEmail=req.AdminEmail?.Trim();s.IsEnabled=req.IsEnabled;s.UpdatedAt=DateTime.UtcNow;
            await db.SaveChangesAsync();return Results.Ok(s);
        });
        super.MapGet("/logs",async(Guid id,AppDbContext db)=>Results.Ok(await db.CompanyEmailDeliveryLogs.AsNoTracking().Where(x=>x.CompanyId==id).OrderByDescending(x=>x.CreatedAt).Take(100).ToListAsync()));
        var admin=app.MapGroup("/api/admin/email").RequireAuthorization(p=>p.RequireRole(nameof(UserRole.CompanyAdmin)));
        admin.MapGet("/settings",async(HttpContext ctx,AppDbContext db)=>{
            var co=await Own(db,ctx);if(co is null)return Results.Forbid();
            return Results.Ok(await db.CompanyEmailSettings.AsNoTracking().SingleOrDefaultAsync(s=>s.CompanyId==co.Id)??new CompanyEmailSettings{CompanyId=co.Id});
        });
        admin.MapGet("/templates",async(HttpContext ctx,AppDbContext db)=>{
            var co=await Own(db,ctx);if(co is null)return Results.Forbid();
            var saved=await db.EmailTemplates.AsNoTracking().Where(t=>t.CompanyId==co.Id).ToListAsync();
            var sample=TenantEmail.Sample(co);
            return Results.Ok(new {tokens=TenantEmail.Tokens(co),templates=TenantEmail.Types(co).Select(type=>saved.FirstOrDefault(x=>x.TemplateType==type)??TenantEmail.Default(co,type)),sample,details=TenantEmail.Types(co).ToDictionary(type=>type,type=>TenantEmail.Details(co,type,sample))});
        });
        admin.MapPut("/templates/{type}",async(string type,TemplateRequest req,HttpContext ctx,AppDbContext db)=>{
            var co=await Own(db,ctx);if(co is null)return Results.Forbid();
            if(!TenantEmail.ValidTemplate(co,type,req.Subject,req.BodyText,req.LogoUrl,req.PrimaryColor))return Results.BadRequest(new {error="Neispravan predložak ili nepoznato dinamičko polje."});
            var t=await db.EmailTemplates.SingleOrDefaultAsync(x=>x.CompanyId==co.Id&&x.TemplateType==type);
            if(t is null){t=new EmailTemplate{CompanyId=co.Id,TemplateType=type};db.EmailTemplates.Add(t);}
            t.Subject=req.Subject;t.BodyText=req.BodyText;t.LogoUrl=req.LogoUrl;t.PrimaryColor=req.PrimaryColor;t.UpdatedAt=DateTime.UtcNow;
            await db.SaveChangesAsync();return Results.Ok(t);
        });
        admin.MapPost("/test",async(TestRequest req,HttpContext ctx,AppDbContext db,IConfiguration config,IHttpClientFactory clients,ILoggerFactory logs)=>{
            var co=await Own(db,ctx);if(co is null)return Results.Forbid();
            if(!TenantEmail.Types(co).Contains(req.TemplateType))return Results.BadRequest();
            // Test recipient is the authenticated account, never an arbitrary address.
            var userId=ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if(!Guid.TryParse(userId,out var uid))return Results.Unauthorized();
            var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==uid&&x.CompanyId==co.Id&&x.Role==UserRole.CompanyAdmin);
            if(user is null)return Results.Forbid();
            var sent=await TenantEmail.SendAsync(db,config,clients,logs.CreateLogger("TenantEmail"),co,req.TemplateType,user.Email,TenantEmail.Sample(co),true);
            return sent==true?Results.Ok(new{accepted=true}):Results.Problem("Email nije prihvaćen. Provjerite adresu, Resend i konfiguraciju.",statusCode:502);
        }).RequireRateLimiting("email-test");
    }
}
