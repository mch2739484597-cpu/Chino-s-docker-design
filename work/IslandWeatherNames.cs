using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

// GeoNames city centres. Only used for a local, approximate display label.
// Never use a matched centre to replace the user's rounded forecast location.
internal static class IslandWeatherNames
{
    const string Fallback = "我的位置";
    const double Radians = Math.PI / 180;
    const double RadiusKm = 30;

    struct City
    {
        internal double Latitude, Longitude;
        internal string Name;
    }

    static readonly Lazy<City[]> Cities = new Lazy<City[]>(Load);

    static City[] Load()
    {
        var cities = new List<City>();
        try
        {
            using (var data = typeof(IslandWeatherNames).Assembly.GetManifestResourceStream("weather.cities.gz"))
            {
                if (data == null) return new City[0];
                using (var zip = new GZipStream(data, CompressionMode.Decompress))
                using (var reader = new StreamReader(zip))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        var fields = line.Split('\t');
                        int lat, lon;
                        if (fields.Length != 3 || fields[2].Length == 0 ||
                            !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out lat) ||
                            !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out lon) ||
                            lat < -9000 || lat > 9000 || lon < -18000 || lon > 18000) continue;
                        cities.Add(new City { Latitude = lat / 100.0, Longitude = lon / 100.0, Name = fields[2] });
                    }
                }
            }
        }
        catch (InvalidDataException) { return new City[0]; }
        catch (IOException) { return new City[0]; }
        return cities.ToArray();
    }

    internal static string Nearby(double lat, double lon)
    {
        if (!(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)) return Fallback;
        // Compare the haversine directly, including across the date line.
        double limit = Math.Sin(RadiusKm / (2 * 6371.0));
        double best = limit * limit, cosLat = Math.Cos(lat * Radians);
        string name = null;
        foreach (var city in Cities.Value)
        {
            if (Math.Abs(city.Latitude - lat) > RadiusKm / 110.0) continue;
            double y = Math.Sin((city.Latitude - lat) * Radians / 2);
            double x = Math.Sin((city.Longitude - lon) * Radians / 2);
            double distance = y * y + cosLat * Math.Cos(city.Latitude * Radians) * x * x;
            if (distance >= best) continue;
            best = distance;
            name = city.Name;
        }
        return name == null ? Fallback : name + "附近";
    }
}
