export type WeatherSceneKind =
  | "clear"
  | "partly_cloudy"
  | "cloudy"
  | "fog"
  | "rain"
  | "snow"
  | "wind"
  | "thunderstorm";

export type WeatherPreviewMode =
  | "auto"
  | "clear"
  | "sunset"
  | "night"
  | "cloudy"
  | "rain"
  | "snow"
  | "wind"
  | "fog"
  | "thunderstorm";

export interface LocalWeatherSnapshot {
  locationName: string;
  temperatureC: number;
  weatherCode: number;
  kind: WeatherSceneKind;
  conditionLabel: string;
  windSpeedKmh: number;
  cloudCover: number; // 0..100
  isDay: boolean;
  sunriseIso: string | null;
  sunsetIso: string | null;
  fetchedAt: number;
  source: "live" | "fallback";
}

export interface MoonPhaseInfo {
  /** Normalized cycle progress in [0, 1): 0=New, 0.25=First Quarter, 0.5=Full, 0.75=Last Quarter */
  phase: number;
  /** Fraction of lunar disc illuminated in [0, 1] */
  illumination: number;
  /** True while waxing (0..0.5), false while waning (0.5..1) */
  waxing: boolean;
  name: string;
}

export interface SunSkyPosition {
  /** Progress across the daytime arc [0, 1] (0 = sunrise, 0.5 = solar noon, 1 = sunset) */
  dayProgress: number;
  /** Normalized altitude [-1, 1] where > 0 is above horizon */
  altitude: number;
  /** Normalized horizontal screen X [0.08, 0.92] */
  screenX: number;
  /** Normalized vertical screen Y [0.14, 0.76] (lower Y = higher in sky) */
  screenY: number;
  /** 0..1 warm orange/amber intensity near sunrise and sunset */
  goldenFactor: number;
  /** True when the sun is below the horizon */
  isNight: boolean;
}

const SYNODIC_MONTH_DAYS = 29.53058867;
// Reference known New Moon: 2000-01-06 18:14:00 UTC
const REF_NEW_MOON_MS = Date.UTC(2000, 0, 6, 18, 14, 0);

export function isDecemberMonth(date: Date = new Date()): boolean {
  return date.getMonth() === 11;
}

export function computeMoonPhase(date: Date = new Date()): MoonPhaseInfo {
  const daysSince = (date.getTime() - REF_NEW_MOON_MS) / 86_400_000;
  let phase = (daysSince % SYNODIC_MONTH_DAYS) / SYNODIC_MONTH_DAYS;
  if (phase < 0) phase += 1;
  const illumination = (1 - Math.cos(phase * Math.PI * 2)) / 2;
  const waxing = phase < 0.5;

  let name = "Full Moon";
  if (phase < 0.03 || phase >= 0.97) name = "New Moon";
  else if (phase < 0.22) name = "Waxing Crescent";
  else if (phase < 0.28) name = "First Quarter";
  else if (phase < 0.47) name = "Waxing Gibbous";
  else if (phase < 0.53) name = "Full Moon";
  else if (phase < 0.72) name = "Waning Gibbous";
  else if (phase < 0.78) name = "Last Quarter";
  else name = "Waning Crescent";

  return { phase, illumination, waxing, name };
}

function parseLocalHourFraction(iso: string | null | undefined, fallbackHour: number): number {
  if (!iso) return fallbackHour;
  const parsed = new Date(iso);
  if (!Number.isNaN(parsed.getTime())) {
    return parsed.getHours() + parsed.getMinutes() / 60;
  }
  const match = iso.match(/T(\d{2}):(\d{2})/);
  if (match) {
    return Number(match[1]) + Number(match[2]) / 60;
  }
  return fallbackHour;
}

export function computeSunPosition(
  date: Date = new Date(),
  sunriseIso?: string | null,
  sunsetIso?: string | null
): SunSkyPosition {
  const hour = date.getHours() + date.getMinutes() / 60 + date.getSeconds() / 3600;
  const sunriseHour = parseLocalHourFraction(sunriseIso, 6.5);
  const sunsetHour = Math.max(sunriseHour + 4, parseLocalHourFraction(sunsetIso, 17.75));
  const span = sunsetHour - sunriseHour;

  if (hour >= sunriseHour && hour <= sunsetHour) {
    const dayProgress = Math.max(0, Math.min(1, (hour - sunriseHour) / span));
    const altitude = Math.sin(dayProgress * Math.PI); // 0 at horizon, 1 at solar noon
    const screenX = 0.1 + dayProgress * 0.8;
    const screenY = 0.68 - altitude * 0.5; // 0.68 near horizon, 0.18 at zenith
    // Strong warm orange glow near sunrise (first 18%) and sunset (last 18%)
    const edgeDist = Math.min(dayProgress, 1 - dayProgress);
    const goldenFactor = Math.max(0, Math.min(1, 1 - edgeDist / 0.2));
    return {
      dayProgress,
      altitude,
      screenX,
      screenY,
      goldenFactor,
      isNight: false,
    };
  }

  // Nighttime: compute moon arc progress across night
  const nightSpan = 24 - span;
  const hoursSinceSunset =
    hour > sunsetHour ? hour - sunsetHour : 24 - sunsetHour + hour;
  const nightProgress = Math.max(0, Math.min(1, hoursSinceSunset / Math.max(1, nightSpan)));
  const moonArc = Math.sin(nightProgress * Math.PI);
  const twilightEdge = Math.min(hoursSinceSunset, Math.max(0, nightSpan - hoursSinceSunset));
  const goldenFactor = twilightEdge < 0.7 ? Math.max(0, (0.7 - twilightEdge) / 0.7) * 0.55 : 0;

  return {
    dayProgress: nightProgress,
    altitude: -0.25 - moonArc * 0.75,
    screenX: 0.14 + nightProgress * 0.72,
    screenY: 0.56 - moonArc * 0.36,
    goldenFactor,
    isNight: true,
  };
}

export function mapWmoWeatherCode(
  code: number,
  windSpeedKmh = 8
): { kind: WeatherSceneKind; label: string; emoji: string } {
  if (code >= 95) {
    return { kind: "thunderstorm", label: "Thunderstorm", emoji: "⛈️" };
  }
  if ((code >= 71 && code <= 77) || code === 85 || code === 86) {
    return { kind: "snow", label: "Snow", emoji: "🌨️" };
  }
  if ((code >= 51 && code <= 67) || (code >= 80 && code <= 82)) {
    return { kind: "rain", label: code >= 63 || code >= 81 ? "Heavy Rain" : "Rain", emoji: "🌧️" };
  }
  if (code === 45 || code === 48) {
    return { kind: "fog", label: "Fog", emoji: "🌫️" };
  }
  if (windSpeedKmh >= 28 && code <= 3) {
    return { kind: "wind", label: "Windy", emoji: "💨" };
  }
  if (code === 3) {
    return { kind: "cloudy", label: "Overcast", emoji: "☁️" };
  }
  if (code === 1 || code === 2) {
    return { kind: "partly_cloudy", label: "Partly Cloudy", emoji: "⛅" };
  }
  return { kind: "clear", label: "Clear Sky", emoji: "☀️" };
}

export function getWeatherEmoji(kind: WeatherSceneKind, isNight: boolean): string {
  switch (kind) {
    case "thunderstorm":
      return "⛈️";
    case "snow":
      return "🌨️";
    case "rain":
      return "🌧️";
    case "fog":
      return "🌫️";
    case "wind":
      return "💨";
    case "cloudy":
      return "☁️";
    case "partly_cloudy":
      return isNight ? "☁️" : "⛅";
    default:
      return isNight ? "🌙" : "☀️";
  }
}

export function createFallbackWeather(date: Date = new Date()): LocalWeatherSnapshot {
  const hour = date.getHours();
  const isDay = hour >= 6 && hour < 18;
  const isDec = isDecemberMonth(date);
  const weatherCode = isDec ? 71 : 1;
  const mapped = mapWmoWeatherCode(weatherCode, 10);
  return {
    locationName: "Local Sky",
    temperatureC: isDec ? 1 : 18,
    weatherCode,
    kind: mapped.kind,
    conditionLabel: mapped.label,
    windSpeedKmh: 10,
    cloudCover: isDec ? 48 : 25,
    isDay,
    sunriseIso: null,
    sunsetIso: null,
    fetchedAt: Date.now(),
    source: "fallback",
  };
}

export function applyWeatherPreviewOverride(
  live: LocalWeatherSnapshot,
  override: WeatherPreviewMode,
  now: Date = new Date()
): { weather: LocalWeatherSnapshot; effectiveDate: Date } {
  if (override === "auto") {
    return { weather: live, effectiveDate: now };
  }

  const baseDate = new Date(now.getTime());
  switch (override) {
    case "clear":
      baseDate.setHours(13, 15, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "clear",
          weatherCode: 0,
          conditionLabel: "Clear Sky",
          cloudCover: 8,
          windSpeedKmh: 8,
          isDay: true,
        },
      };
    case "sunset":
      baseDate.setHours(17, 25, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "partly_cloudy",
          weatherCode: 1,
          conditionLabel: "Golden Sunset",
          cloudCover: 28,
          windSpeedKmh: 10,
          isDay: true,
          sunriseIso: null,
          sunsetIso: null,
        },
      };
    case "night":
      baseDate.setHours(22, 30, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "clear",
          weatherCode: 0,
          conditionLabel: "Starry Night",
          cloudCover: 6,
          windSpeedKmh: 6,
          isDay: false,
          sunriseIso: null,
          sunsetIso: null,
        },
      };
    case "cloudy":
      baseDate.setHours(14, 0, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "cloudy",
          weatherCode: 3,
          conditionLabel: "Drifting Clouds",
          cloudCover: 84,
          windSpeedKmh: 16,
          isDay: true,
        },
      };
    case "rain":
      baseDate.setHours(15, 30, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "rain",
          weatherCode: 63,
          conditionLabel: "Rain Showers",
          cloudCover: 90,
          windSpeedKmh: 20,
          isDay: true,
        },
      };
    case "snow":
      baseDate.setHours(21, 0, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "snow",
          weatherCode: 73,
          conditionLabel: "Snowfall",
          temperatureC: -2,
          cloudCover: 74,
          windSpeedKmh: 14,
          isDay: false,
        },
      };
    case "wind":
      baseDate.setHours(16, 15, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "wind",
          weatherCode: 2,
          conditionLabel: "Gusty Wind",
          cloudCover: 46,
          windSpeedKmh: 42,
          isDay: true,
        },
      };
    case "fog":
      baseDate.setHours(7, 30, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "fog",
          weatherCode: 45,
          conditionLabel: "Misty Fog",
          cloudCover: 88,
          windSpeedKmh: 5,
          isDay: true,
        },
      };
    case "thunderstorm":
      baseDate.setHours(20, 45, 0, 0);
      return {
        effectiveDate: baseDate,
        weather: {
          ...live,
          kind: "thunderstorm",
          weatherCode: 95,
          conditionLabel: "Thunderstorm",
          cloudCover: 98,
          windSpeedKmh: 36,
          isDay: false,
        },
      };
  }
}

export async function fetchLocalWeather(): Promise<LocalWeatherSnapshot> {
  let coordsQuery = "";
  if (typeof navigator !== "undefined" && navigator.geolocation) {
    try {
      const pos = await new Promise<GeolocationPosition>((resolve, reject) => {
        navigator.geolocation.getCurrentPosition(resolve, reject, {
          enableHighAccuracy: false,
          timeout: 2400,
          maximumAge: 15 * 60 * 1000,
        });
      });
      coordsQuery = `?lat=${pos.coords.latitude.toFixed(3)}&lon=${pos.coords.longitude.toFixed(3)}`;
    } catch {
      // Fall back silently to server IP geolocation
    }
  }

  try {
    const resp = await fetch(`/api/weather${coordsQuery}`);
    if (!resp.ok) return createFallbackWeather();
    const data = (await resp.json()) as Partial<LocalWeatherSnapshot>;
    const weatherCode = typeof data.weatherCode === "number" ? data.weatherCode : 0;
    const windSpeedKmh = typeof data.windSpeedKmh === "number" ? data.windSpeedKmh : 8;
    const mapped = mapWmoWeatherCode(weatherCode, windSpeedKmh);
    return {
      locationName:
        typeof data.locationName === "string" && data.locationName.trim()
          ? data.locationName.trim()
          : "Local Weather",
      temperatureC: typeof data.temperatureC === "number" ? Math.round(data.temperatureC) : 14,
      weatherCode,
      kind: data.kind ?? mapped.kind,
      conditionLabel: data.conditionLabel ?? mapped.label,
      windSpeedKmh,
      cloudCover: typeof data.cloudCover === "number" ? data.cloudCover : 25,
      isDay: typeof data.isDay === "boolean" ? data.isDay : true,
      sunriseIso: typeof data.sunriseIso === "string" ? data.sunriseIso : null,
      sunsetIso: typeof data.sunsetIso === "string" ? data.sunsetIso : null,
      fetchedAt: Date.now(),
      source: data.source === "live" ? "live" : "fallback",
    };
  } catch {
    return createFallbackWeather();
  }
}
