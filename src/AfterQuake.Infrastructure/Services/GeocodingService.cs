using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using AfterQuake.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace AfterQuake.Infrastructure.Services;

public class GeocodingService : IGeocodingService
{
    // Nominatim allows one request per second per application. The HttpClient (and this
    // class) is recreated per request, so the throttle must be shared across instances.
    private static readonly SemaphoreSlim Throttle = new(1, 1);
    private static DateTime _lastRequestTime = DateTime.MinValue;
    private static readonly TimeSpan MinRequestInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(24);

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<GeocodingService> _logger;

    public GeocodingService(HttpClient httpClient, IMemoryCache cache, ILogger<GeocodingService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public async Task<string?> ReverseGeocodeAsync(double latitude, double longitude) =>
        (await LookupAsync(latitude, longitude))?.DisplayName;

    public async Task<string?> GetZoneCodeAsync(double latitude, double longitude)
    {
        var result = await LookupAsync(latitude, longitude);
        return result?.Address?.Postcode ?? result?.Address?.Suburb ?? result?.Address?.CityDistrict;
    }

    private async Task<NominatimResponse?> LookupAsync(double latitude, double longitude)
    {
        if (double.IsNaN(latitude) || double.IsNaN(longitude) || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180)
            return null;

        // Invariant culture: with es-* cultures "18.48" would be written "18,48" and the URL would break.
        var lat = latitude.ToString("F6", CultureInfo.InvariantCulture);
        var lon = longitude.ToString("F6", CultureInfo.InvariantCulture);
        var cacheKey = $"geo_{lat}_{lon}";
        if (_cache.TryGetValue(cacheKey, out NominatimResponse? cached))
            return cached;

        await Throttle.WaitAsync();
        try
        {
            var elapsed = DateTime.UtcNow - _lastRequestTime;
            if (elapsed < MinRequestInterval)
                await Task.Delay(MinRequestInterval - elapsed);
            _lastRequestTime = DateTime.UtcNow;

            var response = await _httpClient.GetAsync($"/reverse?lat={lat}&lon={lon}&format=json&addressdetails=1");
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Reverse geocoding failed with status {Status}", (int)response.StatusCode);
                return null;
            }

            var result = await response.Content.ReadFromJsonAsync<NominatimResponse>();
            if (result is not null)
                _cache.Set(cacheKey, result, CacheDuration);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Reverse geocoding unavailable");
            return null;
        }
        finally
        {
            Throttle.Release();
        }
    }

    private class NominatimResponse
    {
        [JsonPropertyName("display_name")]
        public string? DisplayName { get; set; }

        public NominatimAddress? Address { get; set; }
    }

    private class NominatimAddress
    {
        public string? Postcode { get; set; }
        public string? Suburb { get; set; }

        [JsonPropertyName("city_district")]
        public string? CityDistrict { get; set; }
    }
}
