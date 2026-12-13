using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SaaS.Api.Data;
using SaaS.Api.Models;

namespace SaaS.Api.Services;
public static class TenantEmail
{
    static bool coIsMaid(Company c) => c.Slug.Equals("maid-dipa",StringComparison.OrdinalIgnoreCase);
    public static bool IsElko(Company c) => c.Slug.Equals("hidzama-elko",StringComparison.OrdinalIgnoreCase);
    public static string[] Types(Company c) => c.Type == CompanyType.Shop
        ? ["OrderConfirmed","OrderShipped","OrderCompleted","OrderCancelled","OrderAdmin"]
        : IsElko(c) ? ["BookingConfirmed"] : ["BookingReceived","BookingConfirmed","BookingCancelled","BookingAdmin"];
    public static string[] Tokens(Company c) => c.Type == CompanyType.Shop
        ? ["companyName","customerName","orderNumber","orderItems","subtotal","shipping","total","deliveryDate","trackingNumber"]
        : coIsMaid(c) ? ["companyName","customerName","appointmentNumber","appointmentDate","appointmentTime","serviceName","employeeName","price","meetingLocation"]
        : ["companyName","customerName","appointmentNumber","appointmentDate","appointmentTime","serviceName","employeeName","price"];
    public static EmailTemplate Default(Company co,string kind)
    {
        if(co.Slug.Equals("maid-dipa",StringComparison.OrdinalIgnoreCase) && kind.StartsWith("Booking")){
            var title=kind switch {"BookingReceived"=>"Appointment request received","BookingConfirmed"=>"Appointment confirmed","BookingCancelled"=>"Appointment cancelled",_=>"New appointment request"};
            return new EmailTemplate{CompanyId=co.Id,TemplateType=kind,Subject=title+" – {{companyName}}",BodyText="Dear {{customerName}},\n\n"+title+".\n\nKind regards,\n{{companyName}}"};
        }
        var subject=kind switch {
            "OrderConfirmed"=>"Potvrda narudžbe","OrderShipped"=>"Paket je poslan","OrderCompleted"=>"Narudžba završena","OrderCancelled"=>"Narudžba otkazana","OrderAdmin"=>"Nova narudžba",
            "BookingReceived"=>"Termin zaprimljen","BookingConfirmed"=>"Termin potvrđen","BookingCancelled"=>"Termin otkazan",_=>"Novi termin"};
        return new EmailTemplate{CompanyId=co.Id,TemplateType=kind,Subject=subject+" – {{companyName}}",BodyText="Poštovani/a {{customerName}},\n\n"+subject+".\n\nHvala na povjerenju!\n{{companyName}}"};
    }
    public static bool ValidTemplate(Company co,string type,string? subject,string? body,string? logo,string? color) =>
        Types(co).Contains(type) && !string.IsNullOrWhiteSpace(subject) && subject.Length<=250 && !subject.Any(char.IsControl)
        && !string.IsNullOrWhiteSpace(body) && body.Length<=12000 && ApiHelpers.ValidUrl(logo)
        && color is not null && Regex.IsMatch(color,"^#[0-9a-fA-F]{6}$")
        && Regex.Matches(subject+"\n"+body,@"\{\{([^{}]+)\}\}").Cast<Match>().All(m=>Tokens(co).Contains(m.Groups[1].Value));
    public static string Expand(string template,Dictionary<string,string> data) =>
        Regex.Replace(template,@"\{\{([^{}]+)\}\}",m=>data.GetValueOrDefault(m.Groups[1].Value,""));
    public static string Details(Company co,string kind,Dictionary<string,string> data) => co.Type==CompanyType.Shop
        ? Expand("\n\nBroj narudžbe: {{orderNumber}}\n{{orderItems}}\nDostava: {{shipping}} KM\nUkupno: {{total}} KM"+(kind=="OrderCancelled"?"\nNarudžba je otkazana.":kind=="OrderCompleted"?"\nNarudžba je završena.":"\nOčekivana dostava: {{deliveryDate}}\nPraćenje: {{trackingNumber}}\nPlaćanje pouzećem. Molimo pripremite navedeni iznos prilikom dostave."),data)
        : co.Slug.Equals("maid-dipa",StringComparison.OrdinalIgnoreCase)
        ? Expand("\n\nBooking: {{appointmentNumber}}\nDate: {{appointmentDate}}\nTime: {{appointmentTime}}\nService: {{serviceName}}\nConsultant: {{employeeName}}\nPrice: {{price}} EUR",data) + (string.IsNullOrWhiteSpace(data.GetValueOrDefault("meetingLocation")) ? "" : "\nMeeting location: " + data["meetingLocation"])
        : Expand("\n\nRezervacija: {{appointmentNumber}}\nDatum: {{appointmentDate}}\nVrijeme: {{appointmentTime}}\nUsluga: {{serviceName}}\nTerapeut: {{employeeName}}\nCijena: {{price}} KM",data);
    static string Html(string text,EmailTemplate t)
    {
        var color=Regex.IsMatch(t.PrimaryColor,"^#[0-9a-fA-F]{6}$")?t.PrimaryColor:"#304c37";
        var logo=string.IsNullOrWhiteSpace(t.LogoUrl)||!ApiHelpers.ValidUrl(t.LogoUrl)?"":$"<img alt=\"Logo\" width=\"160\" style=\"max-width:100%;height:auto\" src=\"{WebUtility.HtmlEncode(t.LogoUrl)}\"><br>";
        return $"<div dir=\"auto\" style=\"font-family:Arial,sans-serif;max-width:620px;margin:auto\"><div style=\"padding:24px;border-top:8px solid {color};background:#fafafa\">{logo}<div style=\"white-space:pre-wrap;line-height:1.55\">{WebUtility.HtmlEncode(text)}</div></div></div>";
    }
    public static Dictionary<string,string> OrderData(Company co,ShopOrder o) => new() {
        ["companyName"]=co.Name,["customerName"]=o.CustomerName,["orderNumber"]=o.Id.ToString(),
        ["orderItems"]=string.Join("\n",o.Items.Select(i=>$"{i.ProductName} × {i.Quantity}: {i.UnitPrice*i.Quantity:0.00} KM")),
        ["subtotal"]=(o.Total-o.ShippingPrice).ToString("0.00"),["shipping"]=o.ShippingPrice.ToString("0.00"),["total"]=o.Total.ToString("0.00"),
        ["deliveryDate"]=o.EstimatedDeliveryDate?.ToString("dd.MM.yyyy.")??"Nije određen",["trackingNumber"]=o.TrackingNumber??"—"
    };
    public static Dictionary<string,string> BookingData(Company co,BookingAppointment a,BookingService s,BookingEmployee e)
    {
        DateTime local;
        try { local=TimeZoneInfo.ConvertTimeFromUtc(a.StartUtc,TimeZoneInfo.FindSystemTimeZoneById(co.TimeZoneId)); } catch {local=a.StartUtc;}
        return new(){["companyName"]=co.Name,["customerName"]=a.CustomerName,["appointmentNumber"]=a.Id.ToString(),["appointmentDate"]=local.ToString("dd.MM.yyyy."),["appointmentTime"]=local.ToString("HH:mm"),["serviceName"]=s.Name,["employeeName"]=e.Name,["price"]=s.Price.ToString("0.00")};
    }
    public static Dictionary<string,string> Sample(Company co) => Tokens(co).ToDictionary(x=>x,x=>x switch {
        "companyName"=>co.Name,"customerName"=>"Amir Primjer","orderNumber"=>"TEST-001","orderItems"=>"2 × Primjer proizvoda: 20.00 KM",
        "subtotal"=>"20.00","shipping"=>"5.00","total"=>"25.00","deliveryDate"=>"10.12.2026.","trackingNumber"=>"TEST",
        "meetingLocation"=>"Online / Microsoft Teams","appointmentNumber"=>"TEST-001","appointmentDate"=>"10.12.2026.","appointmentTime"=>"14:30","serviceName"=>"Primjer usluge","employeeName"=>"Primjer terapeuta","price"=>"30.00",_=>"—"});
    // null: no tenant config; preserve legacy sender for existing flows.
    public static async Task<bool?> SendAsync(AppDbContext db,IConfiguration config,IHttpClientFactory clients,ILogger logger,Company co,string kind,string? recipient,Dictionary<string,string> data,bool test=false)
    {
        if(!Types(co).Contains(kind))return false;
        try {
            var settings=await db.CompanyEmailSettings.AsNoTracking().SingleOrDefaultAsync(x=>x.CompanyId==co.Id);
            if(settings is null)return null;
            if(!settings.IsEnabled && !test)return false;
            if(!test && kind.EndsWith("Admin"))recipient=settings.AdminEmail;
            if(!ShopEmail.ValidEmail(recipient)||!ShopEmail.ValidEmail(settings.SenderEmail))return false;
            var t=await db.EmailTemplates.AsNoTracking().SingleOrDefaultAsync(x=>x.CompanyId==co.Id&&x.TemplateType==kind)??Default(co,kind);
            if(coIsMaid(co) && !test && kind.StartsWith("Booking") && Guid.TryParse(data.GetValueOrDefault("appointmentNumber"),out var appointmentId))
                data["meetingLocation"]=await db.Appointments.Where(a=>a.Id==appointmentId&&a.CompanyId==co.Id).Select(a=>EF.Property<string>(a,"MeetingLocation")).SingleOrDefaultAsync()??"";
            var subject=Expand(t.Subject,data).Replace("\r"," ").Replace("\n"," ");
            if(subject.Length>240)subject=subject[..240];
            var body=Expand(t.BodyText,data)+Details(co,kind,data);
            var key=config["Email:ResendApiKey"]?.Trim();bool accepted=false;string result="Missing API key";
            if(!string.IsNullOrWhiteSpace(key))
            {
                try {
                    var from=new System.Net.Mail.MailAddress(settings.SenderEmail,settings.SenderName).ToString();
                    using var client=clients.CreateClient();client.Timeout=TimeSpan.FromSeconds(15);
                    using var req=new HttpRequestMessage(HttpMethod.Post,"https://api.resend.com/emails");
                    req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
                    var payload=new Dictionary<string,object>{["from"]=from,["to"]=new[]{recipient!},["subject"]=(test?"[TEST] ":"")+subject,["text"]=body,["html"]=Html(body,t)};
                    if(ShopEmail.ValidEmail(settings.ReplyToEmail))payload["reply_to"]=settings.ReplyToEmail!;
                    req.Content=JsonContent.Create(payload);
                    using var response=await client.SendAsync(req);
                    accepted=response.IsSuccessStatusCode;result="HTTP "+(int)response.StatusCode;
                    if(!accepted) logger.LogWarning("Resend rejected email for tenant {Tenant}: HTTP {Status}",co.Slug,(int)response.StatusCode);
                }catch(Exception ex){result=ex.GetType().Name;logger.LogWarning("Resend request failed for tenant {Tenant}: {Type}",co.Slug,result);}
            }
            if(!accepted) logger.LogWarning("Email delivery failed for tenant {Tenant}: {Result}",co.Slug,result);
            try{
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO public.\"CompanyEmailDeliveryLogs\" (\"Id\",\"CompanyId\",\"TemplateType\",\"Accepted\",\"Result\",\"CreatedAt\") VALUES ({Guid.NewGuid()},{co.Id},{kind},{accepted},{result},{DateTime.UtcNow})");
            }catch(Exception ex){logger.LogWarning("Email log failed: {Type}",ex.GetType().Name);}
            return accepted;
        }catch(Exception ex){logger.LogWarning("Tenant email failed: {Type}",ex.GetType().Name);return false;}
    }
}
