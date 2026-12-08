using System.Globalization;

namespace HotelBooking.Api;

public sealed class ReadYourWritesPolicy(TimeProvider timeProvider, TimeSpan window)
{
    private const string CookieName = "hotel-wrote-at";

    public bool ShouldReadFromPrimary(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue(CookieName, out var value) ||
            !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var wroteAt))
        {
            return false;
        }

        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var cutoff = now - (long)window.TotalMilliseconds;
        return wroteAt >= cutoff && wroteAt <= now;
    }

    public void PinReadsToPrimary(HttpResponse response)
    {
        var wroteAt = timeProvider.GetUtcNow();
        response.Cookies.Append(
            CookieName,
            wroteAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
            new CookieOptions
            {
                Expires = wroteAt.Add(window),
                MaxAge = window,
                Path = "/",
                HttpOnly = true,
                Secure = response.HttpContext.Request.IsHttps,
                SameSite = SameSiteMode.Lax
            });
    }
}
