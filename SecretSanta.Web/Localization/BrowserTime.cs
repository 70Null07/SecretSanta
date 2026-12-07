using System.Globalization;
using Microsoft.JSInterop;

namespace SecretSanta.Web.Localization;

public static class BrowserTime
{
    // Interactive Server executes .NET on the server. Conversion must happen in
    // the browser, otherwise a UTC Docker host silently shifts the chosen time.
    public static async Task<DateTimeOffset?> ToUtcAsync(IJSRuntime js, DateTime? local)
    {
        if (local is null) return null;
        var value = await js.InvokeAsync<string?>("secretSanta.toUtcIso",
            local.Value.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
        if (value is null) throw new ArgumentException("invalid_local_time");
        return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }

    public static async Task<DateTime?> ToLocalAsync(IJSRuntime js, DateTime? utc)
    {
        if (utc is null) return null;
        var value = await js.InvokeAsync<string>("secretSanta.toLocalInput", utc.Value);
        return DateTime.ParseExact(value, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
    }
}
