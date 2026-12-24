namespace UdoWcl.ApiService.Common;

public static class DateTimeExtensions
{
    /// <summary>
    /// Converts a nullable DateTime to UTC, treating Unspecified kind as UTC.
    /// Postgres timestamptz rejects Kind=Unspecified.
    /// </summary>
    public static DateTime? ToUtc(this DateTime? dt) =>
        dt is null ? null : DateTime.SpecifyKind(dt.Value, DateTimeKind.Utc);

    public static DateTime ToUtc(this DateTime dt) =>
        DateTime.SpecifyKind(dt, DateTimeKind.Utc);
}
