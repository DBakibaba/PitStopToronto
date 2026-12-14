using Microsoft.EntityFrameworkCore;
using PitStop.API.Data;
using PitStop.API.Dtos;
using PitStop.API.Models;
using System.Text.Json;

namespace PitStop.API.Services
{
    public class OpenStreetMapService(HttpClient httpClient, PitStopDbContext dbContext, OperatingHoursParser operatingHoursParser)
    {
        private const string SourceName = "OpenStreetMap";

        public Task<(int Imported, int Updated)> GetSupermarketsLocationsAsync()
        {
            string query = """
                [out:json][timeout:60];
                nwr["shop"="supermarket"]["brand"~"Loblaws|Real Canadian Superstore|Metro|Sobeys|FreshCo|No Frills|Food Basics|Walmart"](around:200000,43.7001,-79.4163);
                out center;
                """;

            return ImportLocationsAsync(
                query,
                LocationType.GroceryStore,
                getName: tags => tags.Brand ?? tags.Name ?? "supermarket",
                shouldImport: tags => !string.IsNullOrWhiteSpace(tags.Name));
        }

        public Task<(int Imported, int Updated)> GetHomeDepotLocationAsync()
        {
            string query = """
                [out:json][timeout:25];
                nwr["shop"="doityourself"]["name"="The Home Depot"](around:200000,43.7001,-79.4163);
                out center;
                """;

            return ImportLocationsAsync(
                query,
                LocationType.RetailStore,
                getName: tags => tags.Name ?? "The Home Depot",
                shouldImport: tags => !string.IsNullOrWhiteSpace(tags.Name) && !string.IsNullOrWhiteSpace(tags.Brand));
        }

        public Task<(int Imported, int Updated)> GetCanadianTireLocationsAsync()
        {
            string query = """
                [out:json][timeout:25];
                nwr["shop"="department_store"]["name"="Canadian Tire"](around:200000,43.7001,-79.4163);
                out center;
                """;

            return ImportLocationsAsync(
                query,
                LocationType.RetailStore,
                getName: tags => tags.Name ?? "Canadian Tire");
        }

        public Task<(int Imported, int Updated)> GetTimHortonsLocationsAsync()
        {
            string query = """
                [out:json][timeout:25];
                nwr["name"="Tim Hortons"]["drive_through"="yes"](around:200000,43.7001,-79.4163);
                out center;
                """;

            return ImportLocationsAsync(
                query,
                LocationType.Coffee,
                getName: tags => tags.Name ?? "Tim Hortons");
        }

        public Task<(int Imported, int Updated)> GetMcDonaldsLocationsAsync()
        {
            string query = """
                [out:json][timeout:25];
                nwr["name"="McDonald's"]["drive_through"="yes"](around:200000,43.7001,-79.4163);
                out center;
                """;

            return ImportLocationsAsync(
                query,
                LocationType.Restaurant,
                getName: tags => tags.Name ?? "McDonald's");
        }

        public Task<(int Imported, int Updated)> GetStarbucksLocationsAsync()
        {
            string query = """
                [out:json][timeout:25];
                (
                    nwr["name"="Starbucks"]["outdoor_seating"="yes"](around:200000,43.7001,-79.4163);
                    nwr["name"="Starbucks"]["drive_through"="yes"](around:200000,43.7001,-79.4163);
                );
                out center;
                """;

            return ImportLocationsAsync(
                query,
                LocationType.Coffee,
                getName: tags => tags.Name ?? "Starbucks");
        }

        public Task<(int Imported, int Updated)> GetGasStationsAsync()
        {
            string query = """
                [out:json][timeout:60];
                (
                    nwr["amenity"="fuel"](around:200000,43.7001,-79.4163);
                );
                out center;
                """;

            return ImportLocationsAsync(
                query,
                LocationType.GasStation,
                getName: tags => tags.Brand ?? tags.Name ?? "Gas station");
        }

        // Shared by every import. Each public method above only supplies what is different:
        // the query, the location type, how to pick a name and which results to skip.
        private async Task<(int Imported, int Updated)> ImportLocationsAsync(
            string query,
            LocationType locationType,
            Func<OpenStreetMapTagsDto, string> getName,
            Func<OpenStreetMapTagsDto, bool>? shouldImport = null)
        {
            var elements = await FetchElementsAsync(query);

            var existingLocations = await dbContext.Washrooms.Include(w => w.OperatingHours)
                .Where(washroom => washroom.Source == SourceName)
                .ToListAsync();

            int importedCount = 0;
            int updatedCount = 0;

            foreach (var element in elements)
            {
                double? latitude = element.Lat;
                double? longitude = element.Lon;

                // Buildings (ways and relations) have a center instead of their own coordinates.
                if (!latitude.HasValue || !longitude.HasValue)
                {
                    latitude = element.Center?.Lat;
                    longitude = element.Center?.Lon;
                }

                if (!latitude.HasValue || !longitude.HasValue)
                {
                    continue;
                }

                if (element.Tags is null || string.IsNullOrWhiteSpace(element.Type))
                {
                    continue;
                }

                if (shouldImport is not null && !shouldImport(element.Tags))
                {
                    continue;
                }

                string externalId = $"{element.Type}/{element.Id}";

                var location = existingLocations.FirstOrDefault(
                    washroom => washroom.ExternalId == externalId);

                if (location is null)
                {
                    location = new Washroom
                    {
                        Name = getName(element.Tags),
                        Source = SourceName,
                        ExternalId = externalId,
                        Status = FacilityStatus.Unknown
                    };

                    dbContext.Washrooms.Add(location);
                    existingLocations.Add(location);
                    importedCount++;
                }
                else
                {
                    dbContext.OperatingHours.RemoveRange(location.OperatingHours);
                    updatedCount++;
                }

                // Set for new and existing locations, so the two cases cannot get out of step.
                location.Name = getName(element.Tags);
                location.Latitude = latitude.Value;
                location.Longitude = longitude.Value;
                location.Type = locationType;
                location.Hours = element.Tags.OpeningHours;
                location.OperatingHours = operatingHoursParser.ParseOsmHours(element.Tags.OpeningHours);
                location.IsActive = true;
            }

            await dbContext.SaveChangesAsync();

            return (importedCount, updatedCount);
        }

        private async Task<List<OpenStreetMapElementDto>> FetchElementsAsync(string query)
        {
            string url = "https://overpass-api.de/api/interpreter?data="
                + Uri.EscapeDataString(query);

            var response = await httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync();

            var osmResponse = JsonSerializer.Deserialize<OpenStreetMapResponseDto>(json)
                ?? throw new InvalidOperationException("OSM returned no response object.");

            return osmResponse.Elements;
        }
    }
}
