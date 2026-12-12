using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UI = IslandTools;

internal sealed partial class IslandDesk
{
    [DataContract] sealed class Place
    {
        [DataMember] internal string name { get; set; }
        [DataMember] internal long id { get; set; }
        [DataMember] internal string admin1 { get; set; }
        [DataMember] internal string country { get; set; }
        [DataMember] internal double? latitude { get; set; }
        [DataMember] internal double? longitude { get; set; }
    }
    [DataContract] sealed class Places { [DataMember] internal Place[] results { get; set; } }
    [DataContract] sealed class Conditions
    {
        [DataMember] internal double? temperature_2m { get; set; }
        [DataMember] internal double? apparent_temperature { get; set; }
        [DataMember] internal double? relative_humidity_2m { get; set; }
        [DataMember] internal double? wind_speed_10m { get; set; }
        [DataMember] internal int? weather_code { get; set; }
        [DataMember] internal int? is_day { get; set; }
        [DataMember] internal string time { get; set; }
    }
    [DataContract] sealed class Daily
    {
        [DataMember] internal double?[] temperature_2m_max { get; set; }
        [DataMember] internal double?[] temperature_2m_min { get; set; }
        [DataMember] internal int?[] weather_code { get; set; }
    }
    [DataContract] sealed class Weather
    {
        [DataMember] internal Conditions current { get; set; }
        [DataMember] internal Daily daily { get; set; }
        internal string City;
        internal DateTime Updated;
    }
    Weather lastWeather;
    static string Temperature(double? degrees) { return degrees.HasValue ? degrees.Value.ToString("0") + "°" : "—"; }
    static string SkyName(int? code)
    {
        if (!code.HasValue) return "—";
        if (code == 0) return "晴";
        if (code == 1 || code == 2) return "多云";
        if (code == 3) return "阴";
        if (code == 45 || code == 48) return "雾";
        if (code == 56 || code == 57 || code == 66 || code == 67) return "冻雨";
        if (code >= 51 && code <= 55) return "毛毛雨";
        if (code >= 61 && code <= 65) return code == 65 ? "大雨" : "雨";
        if (code >= 71 && code <= 77) return "雪";
        if (code >= 80 && code <= 82) return "阵雨";
        if (code == 85 || code == 86) return "阵雪";
        return code >= 95 && code <= 99 ? "雷暴" : "—";
    }
    static FrameworkElement ForecastCard(Weather weather)
    {
        var reading = weather.current;
        bool day = reading.is_day != 0;
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        string time = reading.time != null && reading.time.Length >= 16 ? reading.time.Substring(11,5) : "";
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var city = UI.Label(weather.City,Brushes.White,16);
        city.ToolTip = weather.City;
        city.FontWeight = FontWeights.SemiBold;
        details.Children.Add(city);
        details.Children.Add(UI.Label(SkyName(reading.weather_code) + "   ·   当地 " + time,Brushes.White,12));
        panel.Children.Add(UI.Row(details, UI.Label(Temperature(reading.temperature_2m),Brushes.White,35)));
        string humidity = reading.relative_humidity_2m.HasValue ? reading.relative_humidity_2m + "%" : "—";
        string wind = reading.wind_speed_10m.HasValue ? reading.wind_speed_10m.Value.ToString("0.#") + " km/h" : "—";
        var conditions = UI.Label("体感 " + Temperature(reading.apparent_temperature) + "     湿度 " + humidity + "     风速 " + wind,Brushes.White,12);
        conditions.Margin = new Thickness(0,2,0,7);
        panel.Children.Add(conditions);
        var daily = weather.daily;
        if (daily != null && daily.weather_code != null && daily.temperature_2m_max != null && daily.temperature_2m_min != null)
        {
            var strip = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            for (int i = 0; i < Math.Min(3,daily.weather_code.Length); i++)
            {
                var col = new StackPanel { Margin = new Thickness(1,4,1,4) };
                col.Children.Add(Center(new[] {"今天","明天","后天"}[i] + "  " + SkyName(daily.weather_code[i]),Gold,12));
                col.Children.Add(Center(Temperature(daily.temperature_2m_min.ElementAtOrDefault(i)) + " / " +
                    Temperature(daily.temperature_2m_max.ElementAtOrDefault(i)),Brushes.White,14));
                strip.Children.Add(col);
            }
            panel.Children.Add(new Border { Child = strip, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(54,0,0,0)) });
        }
        return Tile(panel,146,new LinearGradientBrush(day ? Color.FromRgb(35,113,167) : Color.FromRgb(49,48,104), Color.FromRgb(26,38,68),55));
    }


    // Only named places explicitly chosen by the user belong in this record.
    // Device fixes and search previews never pass through the preferences writer.
    const string WeatherKey = "WeatherCitiesV1";
    [DataContract] sealed class CityPreferences
    {
        [DataMember] public bool Auto;
        [DataMember] public Place Home;
        [DataMember] public Place[] Saved = new Place[0];
    }

    static bool ValidPlace(Place p)
    {
        return p != null && !string.IsNullOrWhiteSpace(p.name) && p.name.Length <= 160
            && p.latitude >= -90 && p.latitude <= 90 && p.longitude >= -180 && p.longitude <= 180;
    }
    static bool SamePlace(Place a, Place b)
    {
        if (a == null || b == null) return false;
        return (a.id > 0 && a.id == b.id) || (a.latitude == b.latitude && a.longitude == b.longitude);
    }
    static string PlaceLabel(Place p)
    {
        return string.Join(" · ", new[] {p.name,p.admin1,p.country}.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
    }
    static T DecodeWeather<T>(string json)
    {
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
    }
    static CityPreferences ReadCities()
    {
        string json = IslandOptions.Read(WeatherKey);
        if (json.Length != 0 && json.Length <= 131072)
        {
            try
            {
                var prefs = DecodeWeather<CityPreferences>(json);
                if (!ValidPlace(prefs.Home)) prefs.Home = null;
                var saved = new List<Place>();
                foreach (var p in (prefs.Saved ?? new Place[0]).Where(ValidPlace))
                    if (!saved.Any(other => SamePlace(other,p))) saved.Add(p);
                prefs.Saved = saved.ToArray();
                return prefs;
            }
            catch (Exception) { }
        }
        return new CityPreferences();
    }

    // Allow deterministic tests without acquiring a location or touching the network.
    internal Func<string,CancellationToken,Task<string>> WeatherFetch = null;
    internal Func<bool,CancellationToken,Task<double[]>> WeatherLocation = null;
    async Task<T> WeatherGet<T>(string url, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (WeatherFetch != null) return DecodeWeather<T>(await WeatherFetch(url,token).ConfigureAwait(false));
        if ((int)ServicePointManager.SecurityProtocol != 0) ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
        {
            client.Timeout = TimeSpan.FromSeconds(7);
            client.MaxResponseContentBufferSize = 65536;
            using (var response = await client.GetAsync(url,token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using (var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(body);
            }
        }
    }
    async Task<Place[]> LookupCities(string term, CancellationToken token)
    {
        var url = "https://geocoding-api.open-meteo.com/v1/search?language=zh&count=6&name=";
        var places = await WeatherGet<Places>(url + Uri.EscapeDataString(term),token).ConfigureAwait(false);
        var found = new List<Place>();
        foreach (var p in (places == null ? null : places.results) ?? new Place[0])
            if (ValidPlace(p) && !found.Any(other => SamePlace(other,p))) found.Add(p);
        if (found.Count == 0 && term.Length > 2 && "市区县".Contains(term[term.Length-1]))
            return await LookupCities(term.Substring(0,term.Length-1),token).ConfigureAwait(false);
        return found.ToArray();
    }
    async Task<Weather> Forecast(Place place, CancellationToken token)
    {
        string endpoint = string.Format(CultureInfo.InvariantCulture,
            "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&timezone=auto&forecast_days=3" +
            "&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,is_day,weather_code" +
            "&daily=weather_code,temperature_2m_min,temperature_2m_max", place.latitude, place.longitude);
        var weather = await WeatherGet<Weather>(endpoint,token).ConfigureAwait(false);
        if (weather == null || weather.current == null || !weather.current.temperature_2m.HasValue)
            throw new InvalidDataException();
        weather.City = PlaceLabel(place);
        weather.Updated = DateTime.UtcNow;
        return weather;
    }

    // One page can be reparented into a floating window. A newer page owns its
    // own lifetime, so callbacks from an old window cannot change the new view.
    sealed class WeatherPane
    {
        internal readonly StackPanel Root = new StackPanel();
        internal readonly TextBox Input = new TextBox();
        internal readonly Border Body = new Border { Height = 196 };
        internal readonly DispatcherTimer Timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        internal Button Local, Cities;
        internal bool AtHome = true;
    }
    WeatherPane weatherPane;
    CityPreferences locations;
    Weather localWeather;
    Place localPlace;
    string localError;
    CancellationTokenSource localRequest;
    CancellationTokenSource weatherPrompt;
    internal bool WeatherPromptOpen
    {
        get { return weatherPrompt != null && weatherPrompt == localRequest && !weatherPrompt.IsCancellationRequested; }
    }
    DateTime nextForecast;
    static void CancelWeather(ref CancellationTokenSource source)
    {
        var old = source;
        source = null;
        if (old != null) old.Cancel();
    }
    void StopWeather()
    {
        if (weatherPane != null) weatherPane.Timer.Stop();
        weatherPane = null;
        CancelWeather(ref request);
        CancelWeather(ref localRequest);
    }
    bool Current(WeatherPane pane)
    {
        return !disposed && weatherPane == pane && enabled("weather");
    }
    bool SaveCities(WeatherPane pane, bool auto, Place home, Place[] saved)
    {
        var next = new CityPreferences { Auto = auto, Home = home, Saved = saved };
        using (var buffer = new MemoryStream())
        {
            new DataContractJsonSerializer(typeof(CityPreferences)).WriteObject(buffer,next);
            string json = Encoding.UTF8.GetString(buffer.ToArray());
            if (json.Length <= 131072) IslandOptions.Save(WeatherKey,json);
            if (IslandOptions.Read(WeatherKey) != json)
            {
                pane.Body.Child = Notice("城市设置未保存","请检查本机设置或移除不常用的城市");
                return false;
            }
        }
        locations = next;
        UpdateStrip(pane);
        return true;
    }
    void UpdateStrip(WeatherPane pane)
    {
        string name = localPlace != null ? localPlace.name :
            locations.Auto ? "我的位置" : locations.Home != null ? locations.Home.name : "";
        string summary = name.Length == 0 ? "本地天气" : "本地 · " + name;
        if (localWeather != null)
            summary += "   " + Temperature(localWeather.current.temperature_2m) + " " + SkyName(localWeather.current.weather_code);
        if (!string.IsNullOrEmpty(localError)) summary += "  !";
        var label = UI.Label(summary,pane.AtHome ? Gold : Brushes.White,12.5);
        label.ToolTip = summary;
        var icon = UI.Symbol("\uE81D",Gold);
        icon.FontSize = 14;
        icon.Margin = new Thickness(0,0,6,0);
        var content = new DockPanel();
        content.Children.Add(icon);
        content.Children.Add(label);
        pane.Local.Content = content;
        pane.Local.Background = pane.AtHome ? Ink(55,44,31) : Surface;
        pane.Cities.Content = Center("我的城市" + (locations.Saved.Length == 0 ? "" : "  " + locations.Saved.Length),Sky,12.5);
    }
    FrameworkElement WeatherPage()
    {
        StopWeather();
        if (locations == null) locations = ReadCities();
        var pane = weatherPane = new WeatherPane();
        var box = pane.Root;
        var field = UI.Field(pane.Input,"搜索城市，先看天气再添加",Gold);
        pane.Input.MaxLength = 48;
        Action query = () => PreviewWeather(pane,pane.Input.Text.Trim(),null,null);
        pane.Input.KeyDown += (s,e) => {
            if (e.Key == Key.Enter) { e.Handled = true; query(); }
        };
        pane.Local = Button("返回本地",Gold,() => Home(pane));
        pane.Cities = Button("我的城市",Sky,() => ShowCities(pane));
        var settings = Button("位置设置",Hint,() => LocationSettings(pane),"\uE713");
        foreach (var b in new[] {pane.Local,pane.Cities,settings})
        {
            b.MinHeight = 32;
            b.Padding = new Thickness(8,3,8,3);
        }
        box.Children.Add(UI.Row(pane.Local,pane.Cities,settings));
        box.Children.Add(UI.Row(field,Button("查询",Gold,query)));
        box.Children.Add(pane.Body);
        var source = Center("天气  Open-Meteo    ·    地名  GeoNames",Hint,11);
        source.Margin = new Thickness(0,3,0,0);
        box.Children.Add(source);
        RenderHome(pane);
        pane.Timer.Tick += delegate { AutoRefresh(pane); };
        box.Loaded += delegate {
            if (!Current(pane)) return;
            pane.Timer.Start();
            AutoRefresh(pane);
        };
        box.Unloaded += delegate {
            box.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(() => {
                if (weatherPane == pane && !box.IsLoaded) StopWeather();
            }));
        };
        return box;
    }

    static FrameworkElement Notice(string title, string note, params Button[] tools)
    {
        var box = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var symbol = UI.Symbol("\uE81D",Gold);
        symbol.FontSize = 23;
        box.Children.Add(symbol);
        var heading = Center(title,Brushes.White,15);
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0,6,0,4);
        box.Children.Add(heading);
        var detail = Center(note,Hint,12);
        detail.TextWrapping = TextWrapping.Wrap;
        box.Children.Add(detail);
        if (tools.Length > 0)
        {
            var buttons = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0,10,0,0) };
            foreach (var b in tools) { b.Background = Ink(49,50,58); buttons.Children.Add(b); }
            box.Children.Add(buttons);
        }
        return Tile(box,186);
    }

    void ChangeView(WeatherPane pane, bool home)
    {
        CancelWeather(ref request);
        pane.AtHome = home;
        UpdateStrip(pane);
        clear("weather");
    }
    void Home(WeatherPane pane)
    {
        ChangeView(pane,true);
        pane.Input.Clear();
        RenderHome(pane);
        AutoRefresh(pane);
    }
    void AutoRefresh(WeatherPane pane)
    {
        if (Current(pane) && localRequest == null && (locations.Auto || locations.Home != null)
            && DateTime.UtcNow >= nextForecast) RefreshLocal(pane,false,false);
    }
    void RenderHome(WeatherPane pane)
    {
        UpdateStrip(pane);
        if (!pane.AtHome) return;
        lastWeather = localWeather;
        if (localWeather == null)
        {
            if (localRequest != null && !localRequest.IsCancellationRequested)
                pane.Body.Child = Notice("正在更新本地天气…","也可以在上方搜索其他城市");
            else if (!locations.Auto && locations.Home == null) LocationGuide(pane,localError);
            else pane.Body.Child = Notice(localError ?? "本地天气","可在上方搜索城市，选择「设为本地」",
                Button("刷新",Gold,() => RefreshLocal(pane,false,true)),
                Button("管理位置",Sky,() => LocationSettings(pane)));
            return;
        }
        var view = new StackPanel();
        view.Children.Add(ForecastCard(localWeather));
        var info = UI.Label(localError ?? (localRequest != null && !localRequest.IsCancellationRequested ?
            "正在刷新…" : (locations.Auto ? "跟随位置" : "本地城市") + "  ·  " +
            localWeather.Updated.ToLocalTime().ToString("HH:mm") + " 更新"),localError == null ? Hint : Gold,12);
        info.ToolTip = info.Text;
        info.Margin = new Thickness(8,0,0,0);
        view.Children.Add(UI.Row(info,Button("刷新",Sky,() => RefreshLocal(pane,false,true),"\uE72C")));
        pane.Body.Child = view;
    }
    void LocationGuide(WeatherPane pane, string status)
    {
        var choose = Button("手动选城",Sky,() => {
            pane.Input.Focus();
            pane.Input.SelectAll();
            pane.Body.Child = Notice("搜索你的城市","查询后，点「设为本地」即可固定本地天气。\n也可以只预览，不保存。",UseLocation(pane));
        });
        pane.Body.Child = Notice(status ?? "设置本地天气",
            "使用 Windows 定位，向 Open-Meteo 发送\n保留一位小数的经纬度。也可搜索后设为本地。",
            UseLocation(pane),choose);
    }
    Button UseLocation(WeatherPane pane)
    {
        return Button("使用定位",Gold,() => RefreshLocal(pane,true,true));
    }
    void LocationSettings(WeatherPane pane)
    {
        ChangeView(pane,false);
        if (!locations.Auto)
        {
            LocationGuide(pane,locations.Home == null ? null : "本地城市 · " + locations.Home.name);
            return;
        }
        var note = locations.Home == null ? "关闭后，可搜索城市手动设置本地天气。" :
            "关闭后，恢复手动选择的 " + locations.Home.name + "。";
        pane.Body.Child = Notice("已开启 Windows 定位","仅天气页打开时更新，坐标保留一位小数。\n" + note,
            Button("关闭定位",Gold,() => {
                CancelWeather(ref localRequest);
                if (!SaveCities(pane,false,locations.Home,locations.Saved)) return;
                localWeather = null;
                localPlace = null;
                localError = null;
                nextForecast = DateTime.MinValue;
                Home(pane);
            }),Button("重新定位",Sky,() => RefreshLocal(pane,true,true)));
    }

    // Silent refreshes update only the pinned strip while a different city is
    // open. A user-initiated fix is cancellable just like a foreground search.
    async void RefreshLocal(WeatherPane pane, bool interactive, bool direct)
    {
        if (!Current(pane)) return;
        if (direct) ChangeView(pane,true);
        CancelWeather(ref localRequest);
        var source = localRequest = new CancellationTokenSource();
        if (direct) request = source;
        var token = source.Token;
        bool gps = interactive || locations.Auto;
        bool locating = gps;
        localError = null;
        RenderHome(pane);
        try
        {
            var place = locations.Home;
            if (gps)
            {
                var fix = WeatherLocation == null ? await IslandWeatherLocator.Locate(interactive,token,open => {
                        if (open) weatherPrompt = source;
                        else if (weatherPrompt == source) weatherPrompt = null;
                    })
                    : await WeatherLocation(interactive,token);
                token.ThrowIfCancellationRequested();
                var coarse = IslandWeatherLocator.Approximate(fix[0],fix[1]);
                var name = await Task.Run(() => IslandWeatherNames.Nearby(coarse[0],coarse[1]),token);
                place = new Place { name = name, latitude = coarse[0], longitude = coarse[1] };
                locating = false;
            }
            if (!Current(pane) || token.IsCancellationRequested || place == null) return;
            var data = await Task.Run(() => Forecast(place,token),token);
            if (!Current(pane) || token.IsCancellationRequested) return;
            if (interactive && !SaveCities(pane,true,locations.Home,locations.Saved))
            {
                pane.AtHome = false;
                return;
            }
            localPlace = place;
            localWeather = data;
            nextForecast = data.Updated.AddMinutes(15);
            if (interactive) pane.Input.Clear();
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || !Current(pane)) return;
            if (locating && locations.Auto && ex is UnauthorizedAccessException)
            {
                if (lastWeather == localWeather) lastWeather = null;
                localPlace = null;
                localWeather = null;
            }
            localError = locating ? (ex is InvalidOperationException || ex is UnauthorizedAccessException ? ex.Message : "定位不可用，请手动选择城市")
                : (localWeather == null ? "天气暂时不可用，请稍后重试" : "刷新失败，显示上次天气");
            nextForecast = DateTime.UtcNow.AddMinutes(5);
        }
        finally
        {
            if (request == source) request = null;
            if (localRequest == source)
            {
                localRequest = null;
                if (Current(pane)) RenderHome(pane);
            }
            source.Dispose();
        }
    }

    void SetHome(WeatherPane pane, Place place, Weather forecast)
    {
        CancelWeather(ref localRequest);
        if (!SaveCities(pane,false,place,locations.Saved)) return;
        localWeather = forecast;
        localPlace = place;
        localError = null;
        nextForecast = forecast.Updated.AddMinutes(15);
        Home(pane);
    }

    void ShowCities(WeatherPane pane)
    {
        ChangeView(pane,false);
        if (locations.Saved.Length == 0)
        {
            pane.Body.Child = Notice("还没有添加城市","先搜索并预览天气，点「添加城市」后会保存在这里。",
                Button("回到本地天气",Sky,() => Home(pane)));
            return;
        }
        var rows = new StackPanel();
        foreach (var city in locations.Saved)
        {
            var view = Button("查看 " + city.name,Brushes.White,() => PreviewWeather(pane,null,city,null));
            view.Content = UI.Label(PlaceLabel(city));
            var remove = Button("移除 " + city.name,Hint,() => {
                var kept = locations.Saved.Where(p => !SamePlace(p,city)).ToArray();
                if (SaveCities(pane,locations.Auto,locations.Home,kept)) ShowCities(pane);
            },"\uE74D");
            rows.Children.Add(UI.Row(view,remove));
        }
        pane.Body.Child = CityList("已添加的城市",rows);
    }
    static FrameworkElement CityList(string heading, StackPanel rows)
    {
        var box = new StackPanel();
        var text = UI.Label(heading,Hint,12);
        text.Margin = new Thickness(8,5,0,5);
        box.Children.Add(text);
        box.Children.Add(UI.Scroll(rows,164));
        return box;
    }
    void ChoosePlace(WeatherPane pane, Place[] matches)
    {
        var rows = new StackPanel();
        foreach (var p in matches)
        {
            var title = PlaceLabel(p);
            if (matches.Count(m => PlaceLabel(m) == title) > 1)
                title += string.Format(CultureInfo.InvariantCulture,"  ({0:0.00}, {1:0.00})",p.latitude,p.longitude);
            var view = Button(title,Sky,() => PreviewWeather(pane,null,p,matches));
            view.Content = UI.Label(title);
            rows.Children.Add(view);
        }
        pane.Body.Child = CityList("选择要预览的地点",rows);
    }

    async void PreviewWeather(WeatherPane pane, string term, Place selected, Place[] matches)
    {
        if (!Current(pane)) return;
        ChangeView(pane,false);
        lastWeather = null;
        if (selected == null && term.Length < 2)
        {
            if (!locations.Auto && locations.Home == null) LocationGuide(pane,"请至少输入两个字符");
            else pane.Body.Child = Notice("请至少输入两个字符","可输入城市名、拼音或英文名");
            return;
        }
        var source = request = new CancellationTokenSource();
        var token = source.Token;
        pane.Body.Child = Notice("正在查询天气…",selected == null ? term : PlaceLabel(selected));
        try
        {
            if (selected == null)
            {
                matches = await Task.Run(() => LookupCities(term,token),token);
                if (!Current(pane) || token.IsCancellationRequested) return;
                if (matches.Length == 0)
                {
                    pane.Body.Child = Notice("没找到这座城市","试试不带「市」的地名、拼音或英文名");
                    return;
                }
                selected = matches[0];
            }
            var data = await Task.Run(() => Forecast(selected,token),token);
            if (!Current(pane) || token.IsCancellationRequested) return;
            lastWeather = data;
            ShowPreview(pane,selected,data,matches);
            string degrees = Temperature(data.current.temperature_2m), sky = SkyName(data.current.weather_code);
            Result("weather",data.City,sky + "   ·   体感 " + Temperature(data.current.apparent_temperature),
                degrees + " " + sky,data.current.weather_code > 1 ? "\uE753" : "\uE706","#FFCB6D",() => {
                    // Only the activity's explicit "View" action reopens this preview.
                    var active = weatherPane;
                    if (active == null || !Current(active)) return;
                    ChangeView(active,false);
                    active.Input.Text = selected.name;
                    lastWeather = data;
                    ShowPreview(active,selected,data,matches);
                });
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested && Current(pane))
                pane.Body.Child = Notice("天气暂时不可用","请检查网络后重试",
                    Button("重试",Gold,() => PreviewWeather(pane,term,selected,matches)));
        }
        finally
        {
            if (request == source) request = null;
            source.Dispose();
        }
    }
    void ShowPreview(WeatherPane pane, Place place, Weather data, Place[] matches)
    {
        var box = new StackPanel();
        box.Children.Add(ForecastCard(data));
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        bool saved = locations.Saved.Any(p => SamePlace(p,place));
        if (saved)
        {
            actions.Children.Add(Button("已添加",Sky,() => ShowCities(pane)));
            actions.Children.Add(Button("刷新",Brushes.White,() => PreviewWeather(pane,null,place,matches)));
        }
        else
        {
            actions.Children.Add(Button("添加城市",Gold,() => {
                var savedCities = locations.Saved.Concat(new[] {place}).ToArray();
                if (SaveCities(pane,locations.Auto,locations.Home,savedCities)) ShowPreview(pane,place,data,matches);
            }));
            actions.Children.Add(Button("不添加",Hint,() => Home(pane)));
        }
        actions.Children.Add(Button("设为本地",Sky,() => SetHome(pane,place,data)));
        if (matches != null && matches.Length > 1)
            actions.Children.Add(Button("同名地点",Sky,() => ChoosePlace(pane,matches)));
        box.Children.Add(actions);
        pane.Body.Child = box;
    }
}

