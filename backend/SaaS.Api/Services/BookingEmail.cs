using System.Net;
using System.Net.Mail;
using System.Text;
using SaaS.Api.Models;

namespace SaaS.Api.Services;

public static class BookingEmail
{
    // SMTP credentials are read from environment variables; never store them in source control.
    public static async Task<bool> SendConfirmationAsync(
        IConfiguration config, ILogger logger, Company company, BookingAppointment appointment,
        BookingService service, BookingEmployee employee)
    {
        if (string.IsNullOrWhiteSpace(appointment.CustomerEmail)) return false;
        var host = config["Email:SmtpHost"];
        var from = config["Email:From"];
        var username = config["Email:Username"];
        var password = config["Email:Password"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from) ||
            string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("SMTP nije podešen; email potvrda za termin {AppointmentId} nije poslana.", appointment.Id);
            return false;
        }
        if (!int.TryParse(config["Email:SmtpPort"], out var port)) port = 587;
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(company.TimeZoneId);
            var localTime = TimeZoneInfo.ConvertTimeFromUtc(appointment.StartUtc, tz);
            var subject = $"Potvrda termina – {company.Name}";
            var body = new StringBuilder()
                .AppendLine($"Poštovani/a {appointment.CustomerName},")
                .AppendLine()
                .AppendLine($"Vaš termin je potvrđen u {company.Name}.")
                .AppendLine($"Tretman: {service.Name}")
                .AppendLine($"Terapeut: {employee.Name}")
                .AppendLine($"Datum: {localTime:dd.MM.yyyy.}")
                .AppendLine($"Vrijeme: {localTime:HH:mm} (BiH)")
                .AppendLine($"Trajanje: {service.DurationMinutes} minuta")
                .AppendLine($"Cijena: {service.Price:0.00} KM")
                .AppendLine($"Broj rezervacije: {appointment.Id}")
                .AppendLine()
                .AppendLine("Ako želite promijeniti ili otkazati termin, kontaktirajte ordinaciju.")
                .AppendLine()
                .AppendLine($"Srdačan pozdrav, {company.Name}")
                .ToString();

            using var message = new MailMessage
            {
                From = new MailAddress(from),
                Subject = subject,
                SubjectEncoding = Encoding.UTF8,
                Body = body,
                BodyEncoding = Encoding.UTF8
            };
            message.To.Add(new MailAddress(appointment.CustomerEmail));
            using var client = new SmtpClient(host, port)
            {
                EnableSsl = true,
                Credentials = new NetworkCredential(username, password),
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 10000
            };
            await client.SendMailAsync(message);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Slanje potvrde nije uspjelo za termin {AppointmentId}.", appointment.Id);
            return false;
        }
    }
}
