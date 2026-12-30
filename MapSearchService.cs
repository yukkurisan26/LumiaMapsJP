using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Devices.Geolocation;
using Windows.Storage;

namespace LumiaMapsJP
{
    public sealed class PlaceResult
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public string Category { get; set; }
        public string Source { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public double DistanceKm { get; set; }
        public string DistanceLabel
        {
            get
            {
                if (DistanceKm <= 0) return "";
                if (DistanceKm < 1.0) return ((int)Math.Round(DistanceKm * 1000)) + " m";
                if (DistanceKm < 10.0) return DistanceKm.ToString("0.0", CultureInfo.InvariantCulture) + " km";
                return ((int)Math.Round(DistanceKm)) + " km";
            }
        }
    }

    public sealed class RouteResult
    {
        public List<BasicGeoposition> Points { get; set; }
        public double DistanceMeters { get; set; }
        public double DurationSeconds { get; set; }
        public string ModeLabel { get; set; }
        public string Summary
        {
            get
            {
                string dist = DistanceMeters < 1000
                    ? ((int)Math.Round(DistanceMeters)) + " m"
                    : (DistanceMeters / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " km";
                int mins = Math.Max(1, (int)Math.Round(DurationSeconds / 60.0));
                string dur = mins >= 60 ? ((mins / 60) + "時間" + (mins % 60) + "分") : (mins + "分");
                return ModeLabel + "  " + dist + "（約" + dur + "）";
            }
        }
    }

    public sealed class MapSearchService
    {
        private const string YahooKeySetting = "YahooClientId";
        private const string BundledYahooPath = "Config\\yahoo.local.txt";
        private static readonly HttpClient Client = CreateClient();
        private static bool _bundledLoaded;
        private static string _bundledYahooClientId = "";
        public static string LastYahooError { get; private set; } = "";

        private static readonly KeyValuePair<string, string>[] Aliases = new[]
        {
            new KeyValuePair<string, string>("ゆうメンクリ", "ゆうメンタルクリニック"),
            new KeyValuePair<string, string>("メンクリ", "メンタルクリニック"),
            new KeyValuePair<string, string>("ファミマ", "ファミリーマート"),
            new KeyValuePair<string, string>("セブンイレブン", "セブン-イレブン"),
            new KeyValuePair<string, string>("セブン", "セブン-イレブン"),
            new KeyValuePair<string, string>("マック", "マクドナルド"),
            new KeyValuePair<string, string>("マクド", "マクドナルド"),
            new KeyValuePair<string, string>("スタバ", "スターバックス"),
            new KeyValuePair<string, string>("ドンキ", "ドン・キホーテ"),
            new KeyValuePair<string, string>("ヨドバシ", "ヨドバシカメラ"),
            new KeyValuePair<string, string>("ビック", "ビックカメラ"),
            new KeyValuePair<string, string>("マツキヨ", "マツモトキヨシ"),
            new KeyValuePair<string, string>("サイゼ", "サイゼリヤ"),
            new KeyValuePair<string, string>("吉野家", "吉野家"),
            new KeyValuePair<string, string>("ココイチ", "CoCo壱番屋")
        };

        private static HttpClient CreateClient()
        {
            var c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(18);
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "LumiaMapsJP/1.0 (Windows 10 Mobile)");
            return c;
        }

        public static string GetSetting(string key)
        {
            try
            {
                object v;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out v) && v is string s)
                    return s.Trim();
            }
            catch { }
            return "";
        }

        public static void SetSetting(string key, string value)
        {
            try
            {
                string clean = (value ?? "").Trim();
                if (string.IsNullOrEmpty(clean))
                    ApplicationData.Current.LocalSettings.Values.Remove(key);
                else
                    ApplicationData.Current.LocalSettings.Values[key] = clean;
            }
            catch { }
        }

        public static async Task EnsureBundledKeysAsync()
        {
            if (_bundledLoaded) return;
            try
            {
                string fullPath = Path.Combine(Package.Current.InstalledLocation.Path, BundledYahooPath);
                if (File.Exists(fullPath))
                {
                    _bundledYahooClientId = (File.ReadAllText(fullPath, Encoding.UTF8) ?? "").Trim();
                    _bundledLoaded = true;
                    return;
                }
            }
            catch { }
            try
            {
                var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Config/yahoo.local.txt"));
                _bundledYahooClientId = (await FileIO.ReadTextAsync(file) ?? "").Trim();
            }
            catch { }
            _bundledLoaded = true;
        }

        public static bool HasBundledYahooClientId()
        {
            if (!_bundledLoaded)
            {
                try
                {
                    string fullPath = Path.Combine(Package.Current.InstalledLocation.Path, BundledYahooPath);
                    if (File.Exists(fullPath))
                    {
                        _bundledYahooClientId = (File.ReadAllText(fullPath, Encoding.UTF8) ?? "").Trim();
                        _bundledLoaded = true;
                    }
                }
                catch { }
            }
            return !string.IsNullOrEmpty(_bundledYahooClientId);
        }

        public static string GetCustomYahooClientId() { return GetSetting(YahooKeySetting); }
        public static string GetYahooClientId()
        {
            string custom = GetSetting(YahooKeySetting);
            if (!string.IsNullOrEmpty(custom)) return custom;
            HasBundledYahooClientId();
            return _bundledYahooClientId ?? "";
        }
        public static void SetYahooClientId(string key) { SetSetting(YahooKeySetting, key); }

        public static PlaceResult TryParseDirectLocation(string rawQuery)
        {
            string s = (rawQuery ?? "").Trim();
            if (string.IsNullOrEmpty(s)) return null;
            // Match raw "LAT, LON" coordinates
            var m = Regex.Match(s, @"^\s*(-?\d{1,2}\.\d+)\s*[,、\s]\s*(-?\d{1,3}\.\d+)\s*$");
            if (m.Success)
            {
                double lat, lon;
                if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
                    double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out lon) &&
                    lat >= -90 && lat <= 90 && lon >= -180 && lon <= 180)
                {
                    return new PlaceResult
                    {
                        Name = "指定座標",
                        Address = lat.ToString("0.00000", CultureInfo.InvariantCulture) + ", " + lon.ToString("0.00000", CultureInfo.InvariantCulture),
                        Category = "座標",
                        Source = "座標",
                        Latitude = lat,
                        Longitude = lon
                    };
                }
            }
            return null;
        }

        // Always read raw bytes and decode strictly as UTF-8 so missing charset headers never cause mojibake.
        private static async Task<string> GetUtf8Async(string url, CancellationToken ct)
        {
            using (var resp = await Client.GetAsync(url, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                byte[] bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                return Encoding.UTF8.GetString(bytes);
            }
        }

        private static string ExpandAliases(string query)
        {
            string expanded = query;
            foreach (var kv in Aliases)
            {
                if (expanded.Contains(kv.Key) && !expanded.Contains(kv.Value))
                    expanded = expanded.Replace(kv.Key, kv.Value);
            }
            return expanded;
        }

        private static string NormalizePlaceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                if (c == ' ' || c == '\u3000' || c == '-' || c == '‐' || c == '－' || c == '・' || c == '･')
                    continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        public async Task<List<PlaceResult>> SearchAsync(string rawQuery, double refLat, double refLon, CancellationToken ct)
        {
            string q = (rawQuery ?? "").Trim();
            if (string.IsNullOrEmpty(q)) return new List<PlaceResult>();
            LastYahooError = "";
            await EnsureBundledKeysAsync().ConfigureAwait(false);
            string expanded = ExpandAliases(q);
            string yahooKey = GetYahooClientId();

            var tasks = new List<Task<List<PlaceResult>>>();
            if (!string.IsNullOrEmpty(yahooKey))
            {
                // Yahoo! localSearch caps dist at 20 km; run nearby (dist=20) and nationwide (no dist) in parallel.
                tasks.Add(SearchYahooCoreAsync(expanded, refLat, refLon, yahooKey, true, ct));
                tasks.Add(SearchYahooCoreAsync(expanded, refLat, refLon, yahooKey, false, ct));
            }

            // Run Photon (fuzzy Japanese like ゆうメンタル), GSI (official Japan addresses/stations),
            // and Nominatim ja (compound POI search like 渋谷 ファミリーマート) in parallel.
            tasks.Add(SearchPhotonAsync(q, refLat, refLon, ct));
            if (expanded != q)
                tasks.Add(SearchPhotonAsync(expanded, refLat, refLon, ct));
            tasks.Add(SearchGsiAsync(expanded, ct));
            tasks.Add(SearchNominatimAsync(expanded, refLat, refLon, ct));

            var batches = await Task.WhenAll(tasks).ConfigureAwait(false);
            var combined = new List<PlaceResult>();
            foreach (var b in batches)
                if (b != null) combined.AddRange(b);

            foreach (var item in combined)
                item.DistanceKm = HaversineKm(refLat, refLon, item.Latitude, item.Longitude);

            // Deduplicate entries within ~80m sharing the same normalized name (ignores full/half spaces & hyphens)
            var unique = new List<PlaceResult>();
            foreach (var item in combined)
            {
                string norm = NormalizePlaceName(item.Name);
                bool dup = unique.Any(u =>
                    HaversineKm(u.Latitude, u.Longitude, item.Latitude, item.Longitude) < 0.08 &&
                    string.Equals(NormalizePlaceName(u.Name), norm, StringComparison.Ordinal));
                if (!dup) unique.Add(item);
            }

            // Put Yahoo results first when active, then sort by distance
            return unique
                .OrderBy(r => r.Source == "Yahoo" ? 0 : 1)
                .ThenBy(r => r.DistanceKm)
                .Take(25)
                .ToList();
        }

        private static async Task<List<PlaceResult>> SearchYahooCoreAsync(string q, double lat, double lon, string clientId, bool nearbyOnly, CancellationToken ct)
        {
            var list = new List<PlaceResult>();
            try
            {
                string url = "https://map.yahooapis.jp/search/local/V1/localSearch?appid=" +
                    Uri.EscapeDataString(clientId) + "&query=" + Uri.EscapeDataString(q) +
                    "&output=json&results=15";
                if (nearbyOnly)
                {
                    url += "&sort=hybrid&lat=" +
                        lat.ToString("0.0000", CultureInfo.InvariantCulture) + "&lon=" +
                        lon.ToString("0.0000", CultureInfo.InvariantCulture) + "&dist=20";
                }
                string body;
                using (var resp = await Client.GetAsync(url, ct).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                    {
                        LastYahooError = "Yahoo HTTP " + (int)resp.StatusCode;
                        return list;
                    }
                    byte[] bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    body = Encoding.UTF8.GetString(bytes);
                }
                var json = JsonObject.Parse(body);
                if (!json.ContainsKey("Feature")) return list;
                foreach (var v in json.GetNamedArray("Feature"))
                {
                    var f = v.GetObject();
                    string name = GetStr(f, "Name");
                    string coords = GetStr(f.GetNamedObject("Geometry"), "Coordinates");
                    var parts = coords.Split(',');
                    double pLon, pLat;
                    if (parts.Length < 2) continue;
                    if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out pLon)) continue;
                    if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out pLat)) continue;
                    string addr = "";
                    if (f.ContainsKey("Property") && f["Property"].ValueType == JsonValueType.Object)
                        addr = GetStr(f.GetNamedObject("Property"), "Address");
                    if (string.IsNullOrEmpty(name)) continue;
                    list.Add(new PlaceResult
                    {
                        Name = name,
                        Address = addr,
                        Category = "Yahoo",
                        Source = "Yahoo",
                        Latitude = pLat,
                        Longitude = pLon
                    });
                }
            }
            catch (OperationCanceledException) { }
            catch
            {
                if (string.IsNullOrEmpty(LastYahooError))
                    LastYahooError = "Yahoo 接続エラー";
            }
            return list;
        }

        private static async Task<List<PlaceResult>> SearchPhotonAsync(string q, double lat, double lon, CancellationToken ct)
        {
            var list = new List<PlaceResult>();
            try
            {
                string url = "https://photon.komoot.io/api/?q=" + Uri.EscapeDataString(q) +
                    "&limit=10&dedupe=1&lat=" + lat.ToString("0.0000", CultureInfo.InvariantCulture) +
                    "&lon=" + lon.ToString("0.0000", CultureInfo.InvariantCulture) +
                    "&zoom=12&location_bias_scale=0.25";
                var json = JsonObject.Parse(await GetUtf8Async(url, ct).ConfigureAwait(false));
                if (!json.ContainsKey("features")) return list;
                foreach (var v in json.GetNamedArray("features"))
                {
                    var f = v.GetObject();
                    var coords = f.GetNamedObject("geometry").GetNamedArray("coordinates");
                    var props = f.GetNamedObject("properties");
                    string name = GetStr(props, "name");
                    var addrParts = new List<string>();
                    AddIf(addrParts, GetStr(props, "state"));
                    AddIf(addrParts, GetStr(props, "city"));
                    AddIf(addrParts, GetStr(props, "district"));
                    AddIf(addrParts, GetStr(props, "street"));
                    string addr = string.Join(" ", addrParts);
                    if (string.IsNullOrEmpty(name)) name = addr;
                    if (string.IsNullOrEmpty(name)) continue;
                    list.Add(new PlaceResult
                    {
                        Name = name,
                        Address = addr,
                        Category = GetStr(props, "osm_value"),
                        Source = "Photon",
                        Longitude = coords[0].GetNumber(),
                        Latitude = coords[1].GetNumber()
                    });
                }
            }
            catch { }
            return list;
        }

        private static async Task<List<PlaceResult>> SearchGsiAsync(string q, CancellationToken ct)
        {
            var list = new List<PlaceResult>();
            try
            {
                string url = "https://msearch.gsi.go.jp/address-search/AddressSearch?q=" + Uri.EscapeDataString(q);
                var arr = JsonArray.Parse(await GetUtf8Async(url, ct).ConfigureAwait(false));
                for (int i = 0; i < arr.Count && i < 8; i++)
                {
                    var f = arr[i].GetObject();
                    var coords = f.GetNamedObject("geometry").GetNamedArray("coordinates");
                    string title = GetStr(f.GetNamedObject("properties"), "title");
                    if (string.IsNullOrEmpty(title)) continue;
                    list.Add(new PlaceResult
                    {
                        Name = title,
                        Address = "国土地理院",
                        Category = "住所・施設",
                        Source = "GSI",
                        Longitude = coords[0].GetNumber(),
                        Latitude = coords[1].GetNumber()
                    });
                }
            }
            catch { }
            return list;
        }

        private static async Task<List<PlaceResult>> SearchNominatimAsync(string q, double lat, double lon, CancellationToken ct)
        {
            var list = new List<PlaceResult>();
            try
            {
                string url = "https://nominatim.openstreetmap.org/search?q=" + Uri.EscapeDataString(q) +
                    "&format=jsonv2&limit=10&accept-language=ja&countrycodes=jp";
                var arr = JsonArray.Parse(await GetUtf8Async(url, ct).ConfigureAwait(false));
                foreach (var v in arr)
                {
                    var o = v.GetObject();
                    string name = GetStr(o, "name");
                    string display = GetStr(o, "display_name");
                    double pLat, pLon;
                    if (!double.TryParse(GetStr(o, "lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out pLat)) continue;
                    if (!double.TryParse(GetStr(o, "lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out pLon)) continue;
                    if (string.IsNullOrEmpty(name))
                    {
                        int comma = display.IndexOf(',');
                        name = comma > 0 ? display.Substring(0, comma) : display;
                    }
                    list.Add(new PlaceResult
                    {
                        Name = name,
                        Address = display,
                        Category = GetStr(o, "type"),
                        Source = "OSM",
                        Latitude = pLat,
                        Longitude = pLon
                    });
                }
            }
            catch { }
            return list;
        }

        public async Task<PlaceResult> ReverseGeocodeAsync(double lat, double lon, CancellationToken ct)
        {
            try
            {
                string url = "https://photon.komoot.io/reverse?lat=" + lat.ToString("0.000000", CultureInfo.InvariantCulture) +
                    "&lon=" + lon.ToString("0.000000", CultureInfo.InvariantCulture) + "&radius=1&limit=1";
                var json = JsonObject.Parse(await GetUtf8Async(url, ct).ConfigureAwait(false));
                var feats = json.GetNamedArray("features");
                if (feats.Count > 0)
                {
                    var props = feats[0].GetObject().GetNamedObject("properties");
                    string name = GetStr(props, "name");
                    var parts = new List<string>();
                    AddIf(parts, GetStr(props, "state"));
                    AddIf(parts, GetStr(props, "city"));
                    AddIf(parts, GetStr(props, "district"));
                    AddIf(parts, GetStr(props, "street"));
                    string addr = string.Join(" ", parts);
                    return new PlaceResult
                    {
                        Name = string.IsNullOrEmpty(name) ? (string.IsNullOrEmpty(addr) ? "選択した地点" : addr) : name,
                        Address = string.IsNullOrEmpty(addr) ? (lat.ToString("0.00000", CultureInfo.InvariantCulture) + ", " + lon.ToString("0.00000", CultureInfo.InvariantCulture)) : addr,
                        Source = "Photon",
                        Latitude = lat,
                        Longitude = lon
                    };
                }
            }
            catch { }
            return new PlaceResult
            {
                Name = "選択した地点",
                Address = lat.ToString("0.00000", CultureInfo.InvariantCulture) + ", " + lon.ToString("0.00000", CultureInfo.InvariantCulture),
                Source = "",
                Latitude = lat,
                Longitude = lon
            };
        }

        public async Task<RouteResult> GetRouteAsync(double fromLat, double fromLon, double toLat, double toLon, bool walking, CancellationToken ct)
        {
            // Uses BRouter (TLS 1.2 compatible on Windows 10 Mobile 1709; router.project-osrm.org requires TLS 1.3).
            string profile = walking ? "shortest" : "car-fast";
            string url = "https://brouter.de/brouter?lonlats=" +
                fromLon.ToString("0.000000", CultureInfo.InvariantCulture) + "," +
                fromLat.ToString("0.000000", CultureInfo.InvariantCulture) + "|" +
                toLon.ToString("0.000000", CultureInfo.InvariantCulture) + "," +
                toLat.ToString("0.000000", CultureInfo.InvariantCulture) +
                "&profile=" + profile + "&alternativeidx=0&format=geojson";
            var json = JsonObject.Parse(await GetUtf8Async(url, ct).ConfigureAwait(false));
            var features = json.GetNamedArray("features");
            if (features.Count == 0) return null;
            var feat = features[0].GetObject();
            var props = feat.GetNamedObject("properties");
            var coords = feat.GetNamedObject("geometry").GetNamedArray("coordinates");
            var pts = new List<BasicGeoposition>();
            foreach (var c in coords)
            {
                var pair = c.GetArray();
                pts.Add(new BasicGeoposition { Longitude = pair[0].GetNumber(), Latitude = pair[1].GetNumber() });
            }
            double dist = ReadNumberOrString(props, "track-length");
            double dur = ReadNumberOrString(props, "total-time");
            return new RouteResult
            {
                Points = pts,
                DistanceMeters = dist,
                DurationSeconds = dur,
                ModeLabel = walking ? "徒歩" : "車"
            };
        }

        private static double ReadNumberOrString(JsonObject obj, string key)
        {
            IJsonValue v;
            if (obj == null || !obj.TryGetValue(key, out v)) return 0;
            if (v.ValueType == JsonValueType.Number) return v.GetNumber();
            if (v.ValueType == JsonValueType.String)
            {
                double d;
                if (double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            }
            return 0;
        }

        private static string GetStr(JsonObject obj, string key)
        {
            IJsonValue v;
            if (obj == null || !obj.TryGetValue(key, out v) || v.ValueType != JsonValueType.String) return "";
            return v.GetString() ?? "";
        }

        private static void AddIf(List<string> list, string value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !list.Contains(value))
                list.Add(value);
        }

        public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371.0;
            double dLat = (lat2 - lat1) * Math.PI / 180.0;
            double dLon = (lon2 - lon1) * Math.PI / 180.0;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                       Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }
    }
}
