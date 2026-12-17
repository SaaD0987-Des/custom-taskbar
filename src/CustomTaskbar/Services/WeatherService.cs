using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace CustomTaskbar
{
    /// <summary>Current weather from Open-Meteo. Null means "no data".</summary>
    public sealed class WeatherInfo
    {
        public double TempC { get; set; }
        public int Code { get; set; }
        public string Description { get; set; } = "";
    }

    /// <summary>
    /// Open-Meteo current weather (free, no API key):
    /// https://api.open-meteo.com/v1/forecast?latitude=..&amp;longitude=..
    /// &amp;current=temperature_2m,weather_code
    /// Returns null on any failure so the UI hides the weather segment
    /// instead of showing invented weather.
    /// </summary>
    public static class WeatherService
    {
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "CustomTaskbar/" + Versioning.CurrentVersion);
            return client;
        }

        public static async Task<WeatherInfo> FetchAsync(double lat, double lon)
        {
            try
            {
                var url = "https://api.open-meteo.com/v1/forecast"
                    + "?latitude=" + lat.ToString("0.####", CultureInfo.InvariantCulture)
                    + "&longitude=" + lon.ToString("0.####", CultureInfo.InvariantCulture)
                    + "&current=temperature_2m,weather_code";

                using (var response = await Http.GetAsync(url).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        Logger.Error("WeatherService: Open-Meteo returned HTTP "
                            + (int)response.StatusCode);
                        return null;
                    }
                    var json = await response.Content.ReadAsStringAsync()
                        .ConfigureAwait(false);
                    return Parse(json);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("WeatherService.FetchAsync failed", ex);
                return null;
            }
        }

        private static WeatherInfo Parse(string json)
        {
            try
            {
                using (var doc = JsonDocument.Parse(json))
                {
                    JsonElement current;
                    if (!doc.RootElement.TryGetProperty("current", out current))
                        return null;
                    JsonElement tempEl, codeEl;
                    if (!current.TryGetProperty("temperature_2m", out tempEl)
                        || tempEl.ValueKind != JsonValueKind.Number)
                        return null;
                    int code = -1;
                    if (current.TryGetProperty("weather_code", out codeEl)
                        && codeEl.ValueKind == JsonValueKind.Number)
                        codeEl.TryGetInt32(out code);
                    return new WeatherInfo
                    {
                        TempC = tempEl.GetDouble(),
                        Code = code,
                        Description = Describe(code)
                    };
                }
            }
            catch (Exception ex)
            {
                Logger.Error("WeatherService: could not parse Open-Meteo reply", ex);
                return null;
            }
        }

        /// <summary>Short label for a WMO weather interpretation code.</summary>
        public static string Describe(int code)
        {
            switch (code)
            {
                case 0: return "Clear";
                case 1: return "Mostly clear";
                case 2: return "Partly cloudy";
                case 3: return "Overcast";
                case 45:
                case 48: return "Fog";
                case 51:
                case 53:
                case 55: return "Drizzle";
                case 56:
                case 57: return "Freezing drizzle";
                case 61: return "Light rain";
                case 63: return "Rain";
                case 65: return "Heavy rain";
                case 66:
                case 67: return "Freezing rain";
                case 71: return "Light snow";
                case 73: return "Snow";
                case 75: return "Heavy snow";
                case 77: return "Snow grains";
                case 80:
                case 81:
                case 82: return "Rain showers";
                case 85:
                case 86: return "Snow showers";
                case 95: return "Thunderstorm";
                case 96:
                case 99: return "Thunderstorm, hail";
                default: return "";
            }
        }
    }
}
