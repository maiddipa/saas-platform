using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text;
using SaaS.Api.Models;

namespace SaaS.Api.Services;

public static class ShopEmail
{
    public static bool ValidEmail(string? email) =>
        email is { Length: > 0 and <= 254 } && MailAddress.TryCreate(email.Trim(), out var address)
        && string.Equals(address.Address, email.Trim(), StringComparison.OrdinalIgnoreCase);

    public static DateOnly LocalToday(Company company)
    {
        try { return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(company.TimeZoneId))); }
        catch (TimeZoneNotFoundException) { return DateOnly.FromDateTime(DateTime.UtcNow); }
        catch (InvalidTimeZoneException) { return DateOnly.FromDateTime(DateTime.UtcNow); }
    }

    // HTTPS provider supported on Render; optional SMTP fallback uses existing configuration.
    public static async Task<bool> SendAsync(IConfiguration config, IHttpClientFactory clients, ILogger logger, Company company, ShopOrder order, bool shipped)
    {
        if (!ValidEmail(order.CustomerEmail)) return false;
        var from = config["Email:From"];
        var key = config["Email:ResendApiKey"];
        var subject = $"{company.Name} – " + (shipped ? "Narudžba je poslana" : "Potvrda narudžbe");
        var body = new StringBuilder().AppendLine($"Poštovani/a {order.CustomerName},").AppendLine()
            .AppendLine(shipped ? "Vaša narudžba je poslana." : "Hvala! Vaša narudžba je zaprimljena.")
            .AppendLine($"Broj narudžbe: {order.Id}").AppendLine();
        foreach (var item in order.Items)
            body.AppendLine($"{item.ProductName} × {item.Quantity}: {item.UnitPrice * item.Quantity:0.00} KM");
        body.AppendLine($"Dostava: {order.ShippingPrice:0.00} KM").AppendLine($"Ukupno za platiti: {order.Total:0.00} KM");
        if (order.EstimatedDeliveryDate is DateOnly date) body.AppendLine($"Očekivana dostava: {date:dd.MM.yyyy.}");
        if (!string.IsNullOrWhiteSpace(order.TrackingNumber)) body.AppendLine($"Broj za praćenje: {order.TrackingNumber}");
        body.AppendLine().AppendLine("Plaćanje pouzećem. Molimo pripremite navedeni iznos prilikom dostave.").AppendLine($"Srdačan pozdrav, {company.Name}");
        try
        {
            if (string.IsNullOrWhiteSpace(from)) return false;
            if (!string.IsNullOrWhiteSpace(key))
            {
                using var client = clients.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(15);
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                request.Content = JsonContent.Create(new { from, to = new[] { order.CustomerEmail }, subject, text = body.ToString() });
                using var response = await client.SendAsync(request);
                if (response.IsSuccessStatusCode) return true;
                logger.LogWarning("Shop email rejected, order {OrderId}, HTTP {Status}.", order.Id, (int)response.StatusCode);
                return false;
            }
            var host = config["Email:SmtpHost"]; var user = config["Email:Username"]; var password = config["Email:Password"];
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(password)) return false;
            if (!int.TryParse(config["Email:SmtpPort"], out var port)) port = 587;
            using var msg = new MailMessage(from, order.CustomerEmail!, subject, body.ToString()) { BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8 };
            using var smtp = new SmtpClient(host, port) { EnableSsl = true, Credentials = new NetworkCredential(user, password) };
            await smtp.SendMailAsync(msg).WaitAsync(TimeSpan.FromSeconds(15));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Shop email failed, order {OrderId}, error {ErrorType}.", order.Id, ex.GetType().Name);
            return false;
        }
    }
}
