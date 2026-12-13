using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using SaaS.Api.Data;
using SaaS.Api.Models;
using SaaS.Api.Services;

namespace SaaS.Api.Endpoints;

public static class BookingEndpoints
{
    public record ServiceRequest(string Name, int DurationMinutes, decimal Price, bool IsActive = true);
    public record EmployeeRequest(string Name, bool IsActive = true);
    public record WorkingHourRequest(Guid EmployeeId, DayOfWeek DayOfWeek, TimeOnly Start, TimeOnly End);
    public record TimeOffRequest(Guid EmployeeId, DateTime StartUtc, DateTime EndUtc);
    public record AppointmentRequest(Guid ServiceId, Guid EmployeeId, DateTime StartUtc, string CustomerName, string CustomerPhone, string? CustomerEmail, string? MeetingLocation = null);
    public record AppointmentStatusRequest(AppointmentStatus Status);

    public static void MapBookingEndpoints(this WebApplication app)
    {
        var pub = app.MapGroup("/api/public/{slug}/booking");
        pub.MapGet("/services", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Booking);
            return company is null ? Results.NotFound() : Results.Ok(await db.Services.AsNoTracking().Where(x => x.CompanyId == company.Id && x.IsActive).OrderBy(x => x.Name).ToListAsync());
        });
        pub.MapGet("/employees", async (string slug, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Booking);
            return company is null ? Results.NotFound() : Results.Ok(await db.Employees.AsNoTracking().Where(x => x.CompanyId == company.Id && x.IsActive).OrderBy(x => x.Name).ToListAsync());
        });
        pub.MapGet("/availability", async (string slug, Guid serviceId, Guid employeeId, DateOnly date, AppDbContext db) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Booking);
            if (company is null) return Results.NotFound();
            if (date < DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) || date > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(91)))
                return Results.BadRequest(new { error = "Datum mora biti u narednih 90 dana." });
            var service = await db.Services.FirstOrDefaultAsync(s => s.Id == serviceId && s.CompanyId == company.Id && s.IsActive);
            var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == company.Id && e.IsActive);
            if (service is null || employee is null) return Results.NotFound();
            return Results.Ok(await BookingLogic.AvailableSlots(db, company, service, employee, date));
        });
        pub.MapPost("/appointments", async (string slug, AppointmentRequest req, AppDbContext db, IConfiguration config, IHttpClientFactory clients, ILoggerFactory loggerFactory) =>
        {
            var company = await ApiHelpers.PublicCompany(db, slug, CompanyType.Booking);
            if (company is null) return Results.NotFound();
            if (!ApiHelpers.ValidName(req.CustomerName) || !ApiHelpers.ValidName(req.CustomerPhone, 40)
                || (req.MeetingLocation?.Length ?? 0) > 300 || (req.CustomerEmail?.Length ?? 0) > 254 || req.StartUtc.Kind != DateTimeKind.Utc)
                return Results.BadRequest(new { error = "Neispravno ime, telefon ili datum." });
            if (!string.IsNullOrWhiteSpace(req.CustomerEmail) && !System.Net.Mail.MailAddress.TryCreate(req.CustomerEmail, out _))
                return Results.BadRequest(new { error = "Email nije ispravan." });
            if (req.StartUtc < DateTime.UtcNow || req.StartUtc > DateTime.UtcNow.AddDays(91))
                return Results.BadRequest(new { error = "Datum nije dozvoljen." });
            var service = await db.Services.FirstOrDefaultAsync(s => s.Id == req.ServiceId && s.CompanyId == company.Id && s.IsActive);
            var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == req.EmployeeId && e.CompanyId == company.Id && e.IsActive);
            if (service is null || employee is null) return Results.NotFound();

            // Advisory lock je vezan za PostgreSQL transakciju i radnika, pa dva poziva ne mogu
            // istovremeno rezervisati isti slot, čak ni na dva odvojena API servera.
            await using var transaction = await db.Database.BeginTransactionAsync();
            var key = BitConverter.ToInt64(employee.Id.ToByteArray(), 0);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})");
            var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(req.StartUtc, TimeZoneInfo.FindSystemTimeZoneById(company.TimeZoneId)));
            var available = await BookingLogic.AvailableSlots(db, company, service, employee, localDate);
            if (!available.Contains(req.StartUtc)) return Results.Conflict(new { error = "Termin više nije slobodan. Odaberite drugi." });
            var appointment = new BookingAppointment {
                CompanyId = company.Id, ServiceId = service.Id, EmployeeId = employee.Id,
                StartUtc = req.StartUtc, EndUtc = req.StartUtc.AddMinutes(service.DurationMinutes),
                CustomerName = req.CustomerName.Trim(), CustomerPhone = req.CustomerPhone.Trim(), CustomerEmail = req.CustomerEmail?.Trim()
            };
            db.Appointments.Add(appointment);
            db.Entry(appointment).Property<string>("MeetingLocation").CurrentValue = company.Slug == "maid-dipa" ? req.MeetingLocation?.Trim() : null;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            if (!TenantEmail.IsElko(company))
            {
                var emailData=TenantEmail.BookingData(company,appointment,service,employee);
                await TenantEmail.SendAsync(db,config,clients,loggerFactory.CreateLogger("TenantEmail"),company,"BookingReceived",appointment.CustomerEmail,emailData);
                await TenantEmail.SendAsync(db,config,clients,loggerFactory.CreateLogger("TenantEmail"),company,"BookingAdmin",null,emailData);
            }
            return Results.Created($"/api/public/{slug}/booking/appointments/{appointment.Id}", new { appointment.Id, appointment.StartUtc, appointment.EndUtc, appointment.Status });
        }).RequireRateLimiting("public-write");

        var admin = app.MapGroup("/api/admin/booking").RequireAuthorization(p => p.RequireRole(nameof(UserRole.CompanyAdmin)));
        admin.MapGet("/services", async (HttpContext ctx, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            return co is null ? Results.Forbid() : Results.Ok(await db.Services.Where(s => s.CompanyId == co.Id).OrderBy(s => s.Name).ToListAsync());
        });
        admin.MapPost("/services", async (HttpContext ctx, ServiceRequest req, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            if (!ValidService(req)) return Results.BadRequest(new { error = "Neispravni podaci usluge." });
            var s = new BookingService { CompanyId = co.Id, Name = req.Name.Trim(), DurationMinutes = req.DurationMinutes, Price = req.Price, IsActive = req.IsActive };
            db.Services.Add(s); await db.SaveChangesAsync();
            return Results.Created($"/api/admin/booking/services/{s.Id}", s);
        });
        admin.MapPut("/services/{id:guid}", async (Guid id, HttpContext ctx, ServiceRequest req, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            if (!ValidService(req)) return Results.BadRequest(new { error = "Neispravna usluga." });
            var s = await db.Services.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == co.Id);
            if (s is null) return Results.NotFound();
            s.Name = req.Name.Trim(); s.Price = req.Price; s.DurationMinutes = req.DurationMinutes; s.IsActive = req.IsActive;
            await db.SaveChangesAsync(); return Results.Ok(s);
        });
        admin.MapGet("/employees", async (HttpContext ctx, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            return co is null ? Results.Forbid() : Results.Ok(await db.Employees.Where(e => e.CompanyId == co.Id).OrderBy(e => e.Name).ToListAsync());
        });
        admin.MapPost("/employees", async (HttpContext ctx, EmployeeRequest req, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            if (!ApiHelpers.ValidName(req.Name)) return Results.BadRequest(new { error = "Ime nije ispravno." });
            var e = new BookingEmployee { CompanyId = co.Id, Name = req.Name.Trim(), IsActive = req.IsActive };
            db.Employees.Add(e); await db.SaveChangesAsync();
            return Results.Created($"/api/admin/booking/employees/{e.Id}", e);
        });
        admin.MapPut("/employees/{id:guid}", async (Guid id, HttpContext ctx, EmployeeRequest req, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            if (!ApiHelpers.ValidName(req.Name)) return Results.BadRequest(new { error = "Ime nije ispravno." });
            var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == co.Id);
            if (e is null) return Results.NotFound();
            e.Name = req.Name.Trim(); e.IsActive = req.IsActive;
            await db.SaveChangesAsync(); return Results.Ok(e);
        });
        admin.MapGet("/working-hours", async (HttpContext ctx, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            return co is null ? Results.Forbid() : Results.Ok(await db.WorkingHours.Where(x => x.CompanyId == co.Id).OrderBy(x => x.EmployeeId).ThenBy(x => x.DayOfWeek).ToListAsync());
        });
        admin.MapPost("/working-hours", async (HttpContext ctx, WorkingHourRequest req, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            if (req.Start >= req.End || !Enum.IsDefined(req.DayOfWeek) || !await db.Employees.AnyAsync(e => e.Id == req.EmployeeId && e.CompanyId == co.Id))
                return Results.BadRequest(new { error = "Neispravno radno vrijeme ili radnik." });
            var overlapping = await db.WorkingHours.AnyAsync(h => h.CompanyId == co.Id && h.EmployeeId == req.EmployeeId && h.DayOfWeek == req.DayOfWeek && h.Start < req.End && h.End > req.Start);
            if (overlapping) return Results.Conflict(new { error = "Radno vrijeme se preklapa." });
            var hour = new BookingWorkingHour { CompanyId = co.Id, EmployeeId = req.EmployeeId, DayOfWeek = req.DayOfWeek, Start = req.Start, End = req.End };
            db.WorkingHours.Add(hour); await db.SaveChangesAsync();
            return Results.Created($"/api/admin/booking/working-hours/{hour.Id}", hour);
        });
        admin.MapDelete("/working-hours/{id:guid}", async (Guid id, HttpContext ctx, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            var hour = await db.WorkingHours.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == co.Id);
            if (hour is null) return Results.NotFound();
            db.WorkingHours.Remove(hour); await db.SaveChangesAsync(); return Results.NoContent();
        });
        admin.MapGet("/time-off", async (HttpContext ctx, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            return co is null ? Results.Forbid() : Results.Ok(await db.TimeOff.Where(x => x.CompanyId == co.Id).OrderBy(x => x.StartUtc).ToListAsync());
        });
        admin.MapPost("/time-off", async (HttpContext ctx, TimeOffRequest req, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            if (req.StartUtc.Kind != DateTimeKind.Utc || req.EndUtc.Kind != DateTimeKind.Utc || req.EndUtc <= req.StartUtc || !await db.Employees.AnyAsync(e => e.Id == req.EmployeeId && e.CompanyId == co.Id))
                return Results.BadRequest(new { error = "Neispravan period odsustva." });
            var off = new BookingTimeOff { CompanyId = co.Id, EmployeeId = req.EmployeeId, StartUtc = req.StartUtc, EndUtc = req.EndUtc };
            db.TimeOff.Add(off); await db.SaveChangesAsync();
            return Results.Created($"/api/admin/booking/time-off/{off.Id}", off);
        });
        admin.MapDelete("/time-off/{id:guid}", async (Guid id, HttpContext ctx, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            var off = await db.TimeOff.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == co.Id);
            if (off is null) return Results.NotFound();
            db.TimeOff.Remove(off); await db.SaveChangesAsync(); return Results.NoContent();
        });
        admin.MapGet("/appointments", async (HttpContext ctx, AppDbContext db) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            var query = db.Appointments.Where(x => x.CompanyId == co.Id).OrderByDescending(x => x.StartUtc).Take(300);
            if (co.Slug != "maid-dipa") return Results.Ok(await query.ToListAsync());
            return Results.Ok(await query.Select(x=>new {x.Id,x.CompanyId,x.ServiceId,x.EmployeeId,x.StartUtc,x.EndUtc,x.CustomerName,x.CustomerPhone,x.CustomerEmail,x.Status,MeetingLocation=EF.Property<string>(x,"MeetingLocation")}).ToListAsync());
        });
        admin.MapPatch("/appointments/{id:guid}/status", async (
            Guid id, HttpContext ctx, AppointmentStatusRequest req, AppDbContext db,
            IConfiguration config, IHttpClientFactory clients, ILoggerFactory loggerFactory) =>
        {
            var co = await ApiHelpers.AdminCompany(db, ctx.User, CompanyType.Booking);
            if (co is null) return Results.Forbid();
            if (req.Status is not (AppointmentStatus.Confirmed or AppointmentStatus.Cancelled))
                return Results.BadRequest(new { error = "Dozvoljeno je samo potvrđivanje ili otkazivanje." });
            var appt = await db.Appointments.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == co.Id);
            if (appt is null) return Results.NotFound();
            if (appt.Status == req.Status)
                return Results.Conflict(new { error = "Termin već ima odabrani status." });
            if (appt.Status == AppointmentStatus.Cancelled || (appt.Status == AppointmentStatus.Confirmed && req.Status != AppointmentStatus.Cancelled))
                return Results.Conflict(new { error = "Ovaj status nije moguće promijeniti." });
            // Lock the therapist while validating and updating to prevent competing confirmations.
            await using var transaction = await db.Database.BeginTransactionAsync();
            var key = BitConverter.ToInt64(appt.EmployeeId.ToByteArray(), 0);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})");
            if (req.Status == AppointmentStatus.Confirmed)
            {
                var overlap = await db.Appointments.AnyAsync(a =>
                    a.Id != appt.Id && a.CompanyId == co.Id && a.EmployeeId == appt.EmployeeId &&
                    a.Status == AppointmentStatus.Confirmed && a.StartUtc < appt.EndUtc && a.EndUtc > appt.StartUtc);
                if (overlap) return Results.Conflict(new { error = "Termin se preklapa s potvrđenim terminom." });
            }
            appt.Status = req.Status;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            bool emailSent = false;
            if ((req.Status == AppointmentStatus.Confirmed || !TenantEmail.IsElko(co)) && !string.IsNullOrWhiteSpace(appt.CustomerEmail))
            {
                var service = await db.Services.FirstOrDefaultAsync(x => x.Id == appt.ServiceId && x.CompanyId == co.Id);
                var employee = await db.Employees.FirstOrDefaultAsync(x => x.Id == appt.EmployeeId && x.CompanyId == co.Id);
                if (service is not null && employee is not null)
                {
                    var sent=await TenantEmail.SendAsync(db,config,clients,loggerFactory.CreateLogger("TenantEmail"),co,req.Status==AppointmentStatus.Confirmed?"BookingConfirmed":"BookingCancelled",appt.CustomerEmail,TenantEmail.BookingData(co,appt,service,employee));
                    emailSent=sent ?? (req.Status==AppointmentStatus.Confirmed && await BookingEmail.SendConfirmationAsync(config,loggerFactory.CreateLogger("BookingEmail"),co,appt,service,employee));
                }
            }
            return Results.Ok(new { appt.Id, appt.Status, emailSent });
        });
    }

    private static bool ValidService(ServiceRequest req) => ApiHelpers.ValidName(req.Name) && req.DurationMinutes is >= 15 and <= 480 && req.DurationMinutes % 15 == 0 && ApiHelpers.ValidPrice(req.Price);
}
