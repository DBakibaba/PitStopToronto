using PitStop.API.Models;

namespace PitStop.API.Services;

// The current Toronto time is passed in, so this can be tested for any day and time.
public static class OpeningHoursChecker
{
    public static bool IsOpen(Washroom washroom, DateTime torontoNow)
    {
        if (washroom.Status == FacilityStatus.Closed)
        {
            return false;
        }

        if (FindCurrentHours(washroom, torontoNow) is not null)
        {
            return true;
        }

        // No hours saved for today means unknown, so we still show the washroom.
        return FindHoursForDay(washroom, torontoNow.DayOfWeek) is null;
    }

    public static string GetHoursText(Washroom washroom, DateTime torontoNow)
    {
        var hours = FindCurrentHours(washroom, torontoNow)
            ?? FindHoursForDay(washroom, torontoNow.DayOfWeek);

        if (hours is null || !hours.CloseTime.HasValue)
        {
            return "Hours unknown. Check before travelling.";
        }

        TimeOnly close = hours.CloseTime.Value;

        if (hours.OpenTime == TimeOnly.MinValue &&
            (close >= new TimeOnly(23, 59) || close == TimeOnly.MinValue))
        {
            return "Open 24 hours";
        }

        return $"Open until {close.ToString("h:mm tt")}";
    }

    // Returns the hours that make the washroom open right now, or null if there are none.
    private static WashroomOperatingHour? FindCurrentHours(Washroom washroom, DateTime torontoNow)
    {
        TimeOnly currentTime = TimeOnly.FromDateTime(torontoNow);

        var today = FindHoursForDay(washroom, torontoNow.DayOfWeek);

        if (today is not null && !today.IsClosed && currentTime >= today.OpenTime &&
            (IsOvernight(today) || currentTime < today.CloseTime))
        {
            return today;
        }

        // At 1 AM Saturday, a place open Friday 10 PM to 2 AM is still on Friday's hours.
        var yesterday = FindHoursForDay(washroom, torontoNow.AddDays(-1).DayOfWeek);

        if (yesterday is not null && !yesterday.IsClosed &&
            IsOvernight(yesterday) && currentTime < yesterday.CloseTime)
        {
            return yesterday;
        }

        return null;
    }

    private static bool IsOvernight(WashroomOperatingHour hours)
    {
        return hours.CloseTime <= hours.OpenTime;
    }

    private static WashroomOperatingHour? FindHoursForDay(Washroom washroom, DayOfWeek day)
    {
        return washroom.OperatingHours.FirstOrDefault(hours => hours.DayOfWeek == day);
    }
}
