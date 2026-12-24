namespace UdoWcl.ApiService.EngineNo9;

/// <summary>Converts receipt wall-clock times from the Greek business timezone to UTC.</summary>
public static class ReceiptTime
{
    private static readonly TimeZoneInfo AthensTimeZone = ResolveAthensTimeZone();

    public static DateTime FromAthensLocal(DateTime localDateTime)
    {
        var unspecified = DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified);
        if (AthensTimeZone.IsInvalidTime(unspecified))
            throw new ArgumentException("The receipt time does not exist in the Europe/Athens timezone.", nameof(localDateTime));

        return TimeZoneInfo.ConvertTimeToUtc(unspecified, AthensTimeZone);
    }

    /// <summary>Greek wall-clock time for a UTC instant.</summary>
    public static DateTime ToAthensLocal(DateTime utcDateTime) =>
        TimeZoneInfo.ConvertTimeFromUtc(NormalizeUtc(utcDateTime), AthensTimeZone);

    public static DateOnly GetAthensDate(DateTime utcDateTime) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(NormalizeUtc(utcDateTime), AthensTimeZone));

    /// <summary>UTC instant of 00:00 Greek time on the given date.</summary>
    public static DateTime AthensDateStartUtc(DateOnly localDate) =>
        TimeZoneInfo.ConvertTimeToUtc(localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), AthensTimeZone);

    public static (DateTime StartUtc, DateTime EndUtc) GetAthensDayUtcRange(DateTime utcDateTime)
    {
        var localDate = GetAthensDate(utcDateTime);
        var localStart = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var localEnd = localDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        return (
            TimeZoneInfo.ConvertTimeToUtc(localStart, AthensTimeZone),
            TimeZoneInfo.ConvertTimeToUtc(localEnd, AthensTimeZone));
    }

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static TimeZoneInfo ResolveAthensTimeZone()
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Athens", out var timeZone))
            return timeZone;

        return TimeZoneInfo.FindSystemTimeZoneById("GTB Standard Time");
    }
}
