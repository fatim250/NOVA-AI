using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

public enum WeatherSceneKind
{
    Clear,
    PartlyCloudy,
    Cloudy,
    Fog,
    Rain,
    Snow,
    Wind,
    Thunderstorm,
}

public sealed record WeatherSnapshot(
    string LocationName,
    int TemperatureC,
    int WeatherCode,
    WeatherSceneKind Kind,
    string ConditionLabel,
    double WindSpeedKmh,
    int CloudCover,
    bool IsDay,
    DateTime? SunriseLocal,
    DateTime? SunsetLocal,
    DateTimeOffset FetchedAtUtc,
    bool IsLive);

public readonly record struct MoonPhaseInfo(
    double Phase,
    double Illumination,
    bool Waxing,
    string Name);

public readonly record struct SunSkyPosition(
    double DayProgress,
    double Altitude,
    double ScreenX,
    double ScreenY,
    double GoldenFactor,
    bool IsNight);

/// <summary>
/// Zero-NuGet, strictly off-UI-thread local weather & astronomical service.
/// Resolves approximate coordinates via GeoJS IP geolocation and fetches real local weather
/// from Open-Meteo (keyless), with 20-minute caching and offline fallback.
/// </summary>
public sealed class WeatherService
{
    private const double SynodicMonthDays = 29.53058867;
    private static readonly DateTime RefNewMoonUtc = new(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc);

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(8),
    };

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private DateTimeOffset _nextRefreshUtc = DateTimeOffset.MinValue;

    public WeatherSnapshot Latest { get; private set; }
    public event Action<WeatherSnapshot>? WeatherUpdated;

    public WeatherService()
    {
        Latest = CreateFallback(DateTime.Now);
    }

    public static bool IsDecember(DateTime localTime) => localTime.Month == 12;

    public static MoonPhaseInfo ComputeMoonPhase(DateTime date)
    {
        var utc = date.Kind == DateTimeKind.Utc ? date : date.ToUniversalTime();
        double daysSince = (utc - RefNewMoonUtc).TotalDays;
        double phase = (daysSince % SynodicMonthDays) / SynodicMonthDays;
        if (phase < 0) phase += 1.0;

        double illumination = (1.0 - Math.Cos(phase * Math.PI * 2.0)) / 2.0;
        bool waxing = phase < 0.5;

        string name = phase switch
        {
            < 0.03 or >= 0.97 => "New Moon",
            < 0.22 => "Waxing Crescent",
            < 0.28 => "First Quarter",
            < 0.47 => "Waxing Gibbous",
            < 0.53 => "Full Moon",
            < 0.72 => "Waning Gibbous",
            < 0.78 => "Last Quarter",
            _ => "Waning Crescent",
        };

        return new MoonPhaseInfo(phase, illumination, waxing, name);
    }

    public static SunSkyPosition ComputeSunPosition(DateTime now, DateTime? sunriseLocal, DateTime? sunsetLocal)
    {
        double hour = now.Hour + now.Minute / 60.0 + now.Second / 3600.0;
        double sunriseHour = sunriseLocal.HasValue
            ? sunriseLocal.Value.Hour + sunriseLocal.Value.Minute / 60.0
            : 6.5;
        double sunsetHour = sunsetLocal.HasValue
            ? Math.Max(sunriseHour + 4.0, sunsetLocal.Value.Hour + sunsetLocal.Value.Minute / 60.0)
            : 17.75;
        double span = Math.Max(4.0, sunsetHour - sunriseHour);

        if (hour >= sunriseHour && hour <= sunsetHour)
        {
            double p = Math.Clamp((hour - sunriseHour) / span, 0.0, 1.0);
            double altitude = Math.Sin(p * Math.PI);
            double screenX = 0.10 + p * 0.80;
            double screenY = 0.68 - altitude * 0.50;
            double edgeDist = Math.Min(p, 1.0 - p);
            double golden = Math.Clamp(1.0 - edgeDist / 0.20, 0.0, 1.0);
            return new SunSkyPosition(p, altitude, screenX, screenY, golden, false);
        }

        double nightSpan = Math.Max(1.0, 24.0 - span);
        double hoursSinceSunset = hour > sunsetHour ? hour - sunsetHour : 24.0 - sunsetHour + hour;
        double nightP = Math.Clamp(hoursSinceSunset / nightSpan, 0.0, 1.0);
        double moonArc = Math.Sin(nightP * Math.PI);
        double twilightEdge = Math.Min(hoursSinceSunset, Math.Max(0.0, nightSpan - hoursSinceSunset));
        double twilightGolden = twilightEdge < 0.7 ? Math.Clamp((0.7 - twilightEdge) / 0.7, 0.0, 1.0) * 0.55 : 0.0;

        return new SunSkyPosition(
            nightP,
            -0.25 - moonArc * 0.75,
            0.14 + nightP * 0.72,
            0.56 - moonArc * 0.36,
            twilightGolden,
            true);
    }

    public static (WeatherSceneKind Kind, string Label, string Emoji) MapWmoCode(int code, double windKmh)
    {
        if (code >= 95) return (WeatherSceneKind.Thunderstorm, "Thunderstorm", "⛈️");
        if ((code >= 71 && code <= 77) || code is 85 or 86) return (WeatherSceneKind.Snow, "Snow", "🌨️");
        if ((code >= 51 && code <= 67) || (code >= 80 && code <= 82))
        {
            return (WeatherSceneKind.Rain, code >= 63 || code >= 81 ? "Heavy Rain" : "Rain", "🌧️");
        }
        if (code is 45 or 48) return (WeatherSceneKind.Fog, "Fog", "🌫️");
        if (windKmh >= 28 && code <= 3) return (WeatherSceneKind.Wind, "Windy", "💨");
        if (code == 3) return (WeatherSceneKind.Cloudy, "Overcast", "☁️");
        if (code is 1 or 2) return (WeatherSceneKind.PartlyCloudy, "Partly Cloudy", "⛅");
        return (WeatherSceneKind.Clear, "Clear Sky", "☀️");
    }

    public static string GetEmoji(WeatherSceneKind kind, bool isNight) => kind switch
    {
        WeatherSceneKind.Thunderstorm => "⛈️",
        WeatherSceneKind.Snow => "🌨️",
        WeatherSceneKind.Rain => "🌧️",
        WeatherSceneKind.Fog => "🌫️",
        WeatherSceneKind.Wind => "💨",
        WeatherSceneKind.Cloudy => "☁️",
        WeatherSceneKind.PartlyCloudy => isNight ? "☁️" : "⛅",
        _ => isNight ? "🌙" : "☀️",
    };

    public static WeatherSnapshot CreateFallback(DateTime now)
    {
        bool isDay = now.Hour >= 6 && now.Hour < 18;
        bool isDec = IsDecember(now);
        int code = isDec ? 71 : 1;
        var mapped = MapWmoCode(code, 10);
        return new WeatherSnapshot(
            "Local Sky",
            isDec ? 1 : 17,
            code,
            mapped.Kind,
            mapped.Label,
            10,
            isDec ? 48 : 24,
            isDay,
            null,
            null,
            DateTimeOffset.UtcNow,
            false);
    }

    public async Task RefreshAsync(bool force = false, CancellationToken ct = default)
    {
        if (!force && DateTimeOffset.UtcNow < _nextRefreshUtc) return;
        if (!await _refreshLock.WaitAsync(0, ct).ConfigureAwait(false)) return;

        try
        {
            if (!force && DateTimeOffset.UtcNow < _nextRefreshUtc) return;

            double? lat = null;
            double? lon = null;
            string location = "Local Weather";

            using (var geoResp = await Http.GetAsync("https://get.geojs.io/v1/ip/geo.json", ct).ConfigureAwait(false))
            {
                if (geoResp.IsSuccessStatusCode)
                {
                    await using var stream = await geoResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("latitude", out var latEl) &&
                        root.TryGetProperty("longitude", out var lonEl) &&
                        double.TryParse(latEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLat) &&
                        double.TryParse(lonEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLon))
                    {
                        lat = parsedLat;
                        lon = parsedLon;
                        string city = root.TryGetProperty("city", out var cEl) ? cEl.GetString() ?? "" : "";
                        string region = root.TryGetProperty("region", out var rEl) ? rEl.GetString() ?? "" : "";
                        if (!string.IsNullOrWhiteSpace(city))
                        {
                            location = string.IsNullOrWhiteSpace(region) ? city : $"{city}, {region}";
                        }
                    }
                }
            }

            if (!lat.HasValue || !lon.HasValue)
            {
                _nextRefreshUtc = DateTimeOffset.UtcNow.AddMinutes(5);
                return;
            }

            string url = string.Create(
                CultureInfo.InvariantCulture,
                $"https://api.open-meteo.com/v1/forecast?latitude={lat.Value:F4}&longitude={lon.Value:F4}&current=temperature_2m,weather_code,wind_speed_10m,is_day,cloud_cover&daily=sunrise,sunset&forecast_days=1&timezone=auto");

            using var meteoResp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!meteoResp.IsSuccessStatusCode)
            {
                _nextRefreshUtc = DateTimeOffset.UtcNow.AddMinutes(5);
                return;
            }

            await using var meteoStream = await meteoResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var meteoDoc = await JsonDocument.ParseAsync(meteoStream, cancellationToken: ct).ConfigureAwait(false);
            var rootEl = meteoDoc.RootElement;

            int tempC = 14;
            int wmoCode = 0;
            double windKmh = 8;
            int cloudCover = 20;
            bool isDay = DateTime.Now.Hour >= 6 && DateTime.Now.Hour < 18;
            DateTime? sunrise = null;
            DateTime? sunset = null;

            if (rootEl.TryGetProperty("current", out var cur))
            {
                if (cur.TryGetProperty("temperature_2m", out var tEl) && tEl.TryGetDouble(out var tVal))
                    tempC = (int)Math.Round(tVal);
                if (cur.TryGetProperty("weather_code", out var wcEl) && wcEl.TryGetInt32(out var wcVal))
                    wmoCode = wcVal;
                if (cur.TryGetProperty("wind_speed_10m", out var wEl) && wEl.TryGetDouble(out var wVal))
                    windKmh = wVal;
                if (cur.TryGetProperty("cloud_cover", out var ccEl) && ccEl.TryGetInt32(out var ccVal))
                    cloudCover = ccVal;
                if (cur.TryGetProperty("is_day", out var dEl) && dEl.TryGetInt32(out var dVal))
                    isDay = dVal == 1;
            }

            if (rootEl.TryGetProperty("daily", out var daily))
            {
                if (daily.TryGetProperty("sunrise", out var srArr) && srArr.ValueKind == JsonValueKind.Array && srArr.GetArrayLength() > 0 &&
                    DateTime.TryParse(srArr[0].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var srDt))
                {
                    sunrise = srDt;
                }
                if (daily.TryGetProperty("sunset", out var ssArr) && ssArr.ValueKind == JsonValueKind.Array && ssArr.GetArrayLength() > 0 &&
                    DateTime.TryParse(ssArr[0].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var ssDt))
                {
                    sunset = ssDt;
                }
            }

            var mapped = MapWmoCode(wmoCode, windKmh);
            var snap = new WeatherSnapshot(
                location,
                tempC,
                wmoCode,
                mapped.Kind,
                mapped.Label,
                windKmh,
                cloudCover,
                isDay,
                sunrise,
                sunset,
                DateTimeOffset.UtcNow,
                true);

            Latest = snap;
            _nextRefreshUtc = DateTimeOffset.UtcNow.AddMinutes(20);
            WeatherUpdated?.Invoke(snap);
        }
        catch
        {
            // Keep cached/fallback snapshot cleanly without ever disturbing UI
            _nextRefreshUtc = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        finally
        {
            _refreshLock.Release();
        }
    }
}
