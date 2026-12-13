using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SaaS.Api.Data;
using SaaS.Api.Models;
using SaaS.Api.Services;
namespace SaaS.Api.Endpoints;
public static class AlternativaMediaEndpoints {
    static Task<bool> Allowed(HttpContext ctx, AppDbContext db) => db.Companies.AnyAsync(c=>c.Id==Security.CurrentCompanyId(ctx.User)&&c.IsActive&&c.Slug=="alternativa");
    static string Sign(SortedDictionary<string,string> fields,string secret) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join("&",fields.Select(x=>x.Key+"="+x.Value))+secret))).ToLowerInvariant();
    static string[] Categories = ["lectures","humanitarian","news","gallery"];
    static bool ValidId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id,@"^alternativa/(lectures|humanitarian|news|gallery)/[a-f0-9]{32}$");
    static string? Cloud(IConfiguration c)=>c["AlternativaCloudinary:CloudName"];
    static string? Key(IConfiguration c)=>c["AlternativaCloudinary:ApiKey"];
    static string? Secret(IConfiguration c)=>c["AlternativaCloudinary:ApiSecret"];
    static bool Ready(IConfiguration c)=>!string.IsNullOrWhiteSpace(Cloud(c))&&!string.IsNullOrWhiteSpace(Key(c))&&!string.IsNullOrWhiteSpace(Secret(c));
    public record DeleteRequest(string PublicId);
    public static void MapAlternativaMedia(this WebApplication app){
        app.MapGet("/api/public/alternativa/media",async(IConfiguration c,IHttpClientFactory factory)=>{
            if(!Ready(c))return Results.Problem("Cloudinary nije konfigurisan.",statusCode:503);
            var client=factory.CreateClient();
            using var req=new HttpRequestMessage(HttpMethod.Get,$"https://api.cloudinary.com/v1_1/{Cloud(c)}/resources/image/upload?prefix=alternativa%2F&max_results=100");
            req.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes(Key(c)+":"+Secret(c))));
            using var res=await client.SendAsync(req);
            if(!res.IsSuccessStatusCode)return Results.Problem("Galerija trenutno nije dostupna.",statusCode:502);
            using var json=JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return Results.Ok(json.RootElement.GetProperty("resources").EnumerateArray().Where(x=>ValidId(x.GetProperty("public_id").GetString()??"")).Select(x=>new {publicId=x.GetProperty("public_id").GetString(),url=x.GetProperty("secure_url").GetString()}).ToArray());
        });
        var admin=app.MapGroup("/api/admin/alternativa/media").RequireAuthorization(p=>p.RequireRole(nameof(UserRole.CompanyAdmin)));
        admin.MapPost("/upload",async(HttpContext ctx,AppDbContext db,IConfiguration c,IHttpClientFactory factory)=>{
            if(!await Allowed(ctx,db))return Results.Forbid();
            if(!Ready(c))return Results.Problem("Cloudinary nije konfigurisan.",statusCode:503);
            if(!ctx.Request.HasFormContentType||ctx.Request.ContentLength>11_000_000)return Results.BadRequest();
            var form=await ctx.Request.ReadFormAsync();var file=form.Files.GetFile("file");var category=form["category"].ToString();
            if(file is null||file.Length==0||file.Length>10_000_000||!Categories.Contains(category)||!new[]{"image/jpeg","image/png","image/webp"}.Contains(file.ContentType))return Results.BadRequest();
            var fields=new SortedDictionary<string,string>(StringComparer.Ordinal){{"public_id","alternativa/"+category+"/"+Guid.NewGuid().ToString("N")},{"timestamp",DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()}};
            using var body=new MultipartFormDataContent();foreach(var f in fields)body.Add(new StringContent(f.Value),f.Key);
            body.Add(new StringContent(Key(c)!),"api_key");body.Add(new StringContent(Sign(fields,Secret(c)!)),"signature");
            using var stream=file.OpenReadStream();body.Add(new StreamContent(stream),"file",file.FileName);
            using var res=await factory.CreateClient().PostAsync($"https://api.cloudinary.com/v1_1/{Cloud(c)}/image/upload",body);
            return res.IsSuccessStatusCode?Results.Ok():Results.Problem("Upload nije uspio.",statusCode:502);
        });
        admin.MapPost("/delete",async(DeleteRequest input,HttpContext ctx,AppDbContext db,IConfiguration c,IHttpClientFactory factory)=>{
            if(!await Allowed(ctx,db))return Results.Forbid();
            if(!Ready(c)||!ValidId(input.PublicId))return Results.BadRequest();
            var fields=new SortedDictionary<string,string>(StringComparer.Ordinal){{"public_id",input.PublicId},{"timestamp",DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()},{"invalidate","true"}};
            var signature=Sign(fields,Secret(c)!);fields.Add("api_key",Key(c)!);fields.Add("signature",signature);
            using var res=await factory.CreateClient().PostAsync($"https://api.cloudinary.com/v1_1/{Cloud(c)}/image/destroy",new FormUrlEncodedContent(fields));
            return res.IsSuccessStatusCode?Results.Ok():Results.Problem("Brisanje nije uspjelo.",statusCode:502);
        });
    }
}