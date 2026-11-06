using Microsoft.EntityFrameworkCore;
using SaaS.Api.Data;
using SaaS.Api.Models;

namespace SaaS.Api.Services;

public static class BookingLogic
{
    public static async Task<List<DateTime>> AvailableSlots(AppDbContext db, Company company, BookingService service, BookingEmployee employee, DateOnly date)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(company.TimeZoneId);
        var hours = await db.WorkingHours.AsNoTracking().Where(w => w.CompanyId == company.Id && w.EmployeeId == employee.Id && w.DayOfWeek == date.DayOfWeek).ToListAsync();
        if (hours.Count == 0) return [];
        var localDay = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var lower = TimeZoneInfo.ConvertTimeToUtc(localDay.AddDays(-1), tz);
        var upper = TimeZoneInfo.ConvertTimeToUtc(localDay.AddDays(2), tz);
        var taken = await db.Appointments.AsNoTracking().Where(a => a.CompanyId == company.Id && a.EmployeeId == employee.Id && a.Status == AppointmentStatus.Confirmed && a.StartUtc < upper && a.EndUtc > lower).ToListAsync();
        var off = await db.TimeOff.AsNoTracking().Where(t => t.CompanyId == company.Id && t.EmployeeId == employee.Id && t.StartUtc < upper && t.EndUtc > lower).ToListAsync();
        List<DateTime> slots = [];
        foreach (var window in hours)
        {
            var current = localDay.Add(window.Start.ToTimeSpan());
            var end = localDay.Add(window.End.ToTimeSpan());
            while (current.AddMinutes(service.DurationMinutes) <= end)
            {
                if (!tz.IsInvalidTime(current) && !tz.IsAmbiguousTime(current))
                {
                    var utc = TimeZoneInfo.ConvertTimeToUtc(current, tz);
                    var finish = utc.AddMinutes(service.DurationMinutes);
                    if (utc > DateTime.UtcNow.AddMinutes(2)
                        && !taken.Any(a => a.StartUtc < finish && a.EndUtc > utc)
                        && !off.Any(t => t.StartUtc < finish && t.EndUtc > utc))
                        slots.Add(utc);
                }
                current = current.AddMinutes(15);
            }
        }
        return slots.Distinct().OrderBy(x => x).ToList();
    }
}
