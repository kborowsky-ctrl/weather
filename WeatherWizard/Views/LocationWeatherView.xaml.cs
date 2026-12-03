using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WeatherWizard.Models;
using WeatherWizard.Services;
using WeatherWizard.ViewModels;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace WeatherWizard.Views;

public sealed partial class LocationWeatherView : UserControl
{
    private LocationWeatherViewModel? _vm;
    private IRandomAccessStream? _heldRadarStream;
    private DispatcherTimer? _pressureBlinkTimer;
    private DispatcherTimer? _radarFlipTimer;
    private bool _radarAvailable;
    private List<RadarFrame> _radarFrames = [];
    private int _radarFrameIndex;
    private string? _loadedRadarUrl;
    private bool _appSettingsHandlerWired;
    private int _radarPixelWidth;
    private int _radarPixelHeight;
    private double? _radarSiteLat;
    private double? _radarSiteLon;
    private string? _radarSiteIdLoaded;

    private const double RadarZoomScale = 2.6;

    private enum RadarFrameKind { NwsRegional, NwsZoomed, Custom }

    private sealed record RadarFrame(RadarFrameKind Kind, string ImageUrl, string Hint, string? BaseMapUrl = null);

    private string? _loadedBaseMapUrl;

    private sealed record BadgeItem(
        string Key,
        string Text,
        Windows.UI.Color Background,
        Windows.UI.Color Foreground,
        bool HasBorder,
        Action Open);

    public string VersionDisplay => AppVersion.Display;

    public event EventHandler? ContentLayoutChanged;

    public LocationWeatherView()
    {
        InitializeComponent();
    }

    private void WeatherContentStack_SizeChanged(object sender, SizeChangedEventArgs e) =>
        NotifyContentLayoutChanged();

    private void NotifyContentLayoutChanged() =>
        ContentLayoutChanged?.Invoke(this, EventArgs.Empty);

    private void RefreshLink_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        global::WeatherWizard.App.Current.RequestMainRefresh();
    }

    private void RadarImageHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not FrameworkElement host)
            return;

        var w = host.ActualWidth;
        if (w <= 0 || double.IsNaN(w))
            return;

        UpdateRadarHostHeight();
        UpdateRadarClip();
        ApplyCurrentRadarFramePresentation();
        NotifyContentLayoutChanged();
    }

    public void Attach(LocationWeatherViewModel vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            StopPressureBlink();
            StopRadarFlipTimer();
        }

        _vm = vm;
        DataContext = vm;
        _vm.PropertyChanged += OnVmPropertyChanged;

        if (!_appSettingsHandlerWired)
        {
            App.Current.Locations.Changed += OnAppSettingsChanged;
            _appSettingsHandlerWired = true;
        }

        SyncSunEvent();
        SyncAlertSlot();
        SyncErrorInfo();
        SyncPressureArrow();
        _ = NavigateMapAsync();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LocationWeatherViewModel.CurrentConditions))
        {
            SyncPressureArrow();
            SyncSunEvent();
        }

        if (e.PropertyName is nameof(LocationWeatherViewModel.ActiveAlerts)
            or nameof(LocationWeatherViewModel.HasAlertDetails)
            or nameof(LocationWeatherViewModel.AlertSummary)
            or nameof(LocationWeatherViewModel.IsOffline)
            or nameof(LocationWeatherViewModel.AfdImpact)
            or nameof(LocationWeatherViewModel.WeekAheadThreats)
            or nameof(LocationWeatherViewModel.HasWeekAheadThreat)
            or nameof(LocationWeatherViewModel.WeekAheadThreatBadgeText)
            or nameof(LocationWeatherViewModel.Pollen)
            or nameof(LocationWeatherViewModel.SeasonalOutlook)
            or nameof(LocationWeatherViewModel.HasSeasonalOutlook)
            or nameof(LocationWeatherViewModel.SeasonalOutlookLinkText))
            SyncAlertSlot();

        if (e.PropertyName is nameof(LocationWeatherViewModel.ErrorBanner) or nameof(LocationWeatherViewModel.HasError))
            SyncErrorInfo();

        if (e.PropertyName is nameof(LocationWeatherViewModel.RadarStamp))
            _ = RestartRadarCarouselAsync();
    }

    private void OnAppSettingsChanged(object? sender, EventArgs e)
    {
        _ = DispatcherQueue.TryEnqueue(() => _ = RestartRadarCarouselAsync());
    }

    /// <summary>
    /// Under AQI: show the next solar event — sunset during the day, sunrise in the evening/night.
    /// </summary>
    private void SyncSunEvent()
    {
        if (_vm is null)
        {
            SunEventText.Visibility = Visibility.Collapsed;
            return;
        }

        var cc = _vm.CurrentConditions;
        var now = cc.ObservationTime ?? DateTimeOffset.Now;
        string? label = null;

        if (SolarTimeHelper.IsNight(now, cc.SunriseToday, cc.SunsetToday))
        {
            var sunrise = ResolveNextSunrise(now, cc.SunriseToday);
            if (sunrise is { } sr)
                label = $"Sunrise {sr.ToLocalTime():t}";
        }
        else if (cc.SunsetToday is { } sunset)
        {
            label = $"Sunset {sunset.ToLocalTime():t}";
        }

        if (string.IsNullOrWhiteSpace(label))
        {
            SunEventText.Visibility = Visibility.Collapsed;
            SunEventText.Text = "";
            return;
        }

        SunEventText.Text = label;
        SunEventText.Visibility = Visibility.Visible;
    }

    private DateTimeOffset? ResolveNextSunrise(DateTimeOffset now, DateTimeOffset? sunriseToday)
    {
        if (sunriseToday is { } today && now < today)
            return today;

        foreach (var day in _vm?.ForecastDays ?? [])
        {
            if (day.SunriseAt is { } sr && sr > now)
                return sr;
        }

        return sunriseToday;
    }

    /// <summary>
    /// Severe-weather strip: clickable badges on one line. Active NWS alerts override every
    /// other badge until they clear. Offline / empty states use plain text.
    /// </summary>
    private void SyncAlertSlot()
    {
        if (_vm is null)
            return;

        // Forecast days usually land after current conditions; refresh sun text here too.
        SyncSunEvent();

        AlertBadgesPanel.Children.Clear();

        if (_vm.IsOffline)
        {
            AlertSlotText.Text = "No internet connection";
            AlertSlotText.Visibility = Visibility.Visible;
            return;
        }

        var badges = new List<BadgeItem>();
        var label = _vm.Location.TabLabel;

        // Active severe / NWS alerts override pollen, seasonal, AFD, and week-ahead badges.
        if (_vm.ActiveAlerts.Count > 0)
        {
            var alerts = _vm.ActiveAlerts;
            foreach (var name in NwsAlertDisplayFormatter.GetDisplaySummaries(alerts))
            {
                badges.Add(new BadgeItem(
                    $"alert:{name}",
                    name,
                    Windows.UI.Color.FromArgb(255, 0xFF, 0x57, 0x22),
                    Windows.UI.Color.FromArgb(255, 255, 255, 255),
                    HasBorder: false,
                    () => new AlertDetailsWindow(alerts, label).Activate()));
            }

            if (badges.Count == 0)
            {
                badges.Add(new BadgeItem(
                    "alerts",
                    _vm.AlertSummary,
                    Windows.UI.Color.FromArgb(255, 0xFF, 0x57, 0x22),
                    Windows.UI.Color.FromArgb(255, 255, 255, 255),
                    HasBorder: false,
                    () => new AlertDetailsWindow(alerts, label).Activate()));
            }
        }
        else
        {
            if (_vm.AfdImpact is { Messages.Count: > 0 } afd)
            {
                badges.Add(new BadgeItem(
                    "afd",
                    afd.BadgeText,
                    AfdImpactColors.BackgroundFor(afd.Kind),
                    AfdImpactColors.ForegroundFor(afd.Kind),
                    HasBorder: false,
                    () => new AfdImpactWindow(afd, label).Activate()));
            }

            if (_vm.WeekAheadThreats is { Threats.Count: > 0 } threats)
            {
                foreach (var t in threats.Threats)
                {
                    badges.Add(new BadgeItem(
                        $"threat:{t.Kind}",
                        $"{t.Title} ({t.ShortDays})",
                        WeekAheadThreatColors.BackgroundFor(t.Kind),
                        WeekAheadThreatColors.ForegroundFor(t.Kind),
                        HasBorder: false,
                        () => new WeekAheadThreatWindow(threats, label).Activate()));
                }
            }

            if (_vm.Pollen is { IsElevated: true } pollen)
            {
                badges.Add(new BadgeItem(
                    "pollen",
                    pollen.BadgeText,
                    PollenColors.BackgroundFor(pollen),
                    PollenColors.ForegroundFor(pollen),
                    HasBorder: false,
                    () => new PollenDetailsWindow(pollen, label).Activate()));
            }

            if (_vm.HasSeasonalOutlook && _vm.SeasonalOutlook is { } seasonal)
            {
                var code = seasonal.Target.Code;
                badges.Add(new BadgeItem(
                    "seasonal",
                    _vm.SeasonalOutlookLinkText,
                    SeasonalOutlookColors.BackgroundFor(code),
                    SeasonalOutlookColors.ForegroundFor(code),
                    HasBorder: string.Equals(code, "DJF", StringComparison.OrdinalIgnoreCase),
                    () => new SeasonalOutlookDetailsWindow(seasonal, label).Activate()));
            }
        }

        if (badges.Count == 0)
        {
            AlertSlotText.Text = string.IsNullOrWhiteSpace(_vm.AlertSummary)
                ? "No active weather alerts."
                : _vm.AlertSummary;
            AlertSlotText.Visibility = Visibility.Visible;
            return;
        }

        AlertSlotText.Visibility = Visibility.Collapsed;
        foreach (var badge in badges)
            AlertBadgesPanel.Children.Add(BuildBadgeButton(badge));
    }

    private static Border BuildBadgeButton(BadgeItem badge)
    {
        var text = new TextBlock
        {
            Text = badge.Text,
            FontSize = 11,
            TextWrapping = TextWrapping.WrapWholeWords,
            Foreground = new SolidColorBrush(badge.Foreground),
        };

        var link = new HyperlinkButton
        {
            Content = text,
            MinHeight = 0,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(badge.Foreground),
        };
        link.Click += (_, _) => badge.Open();

        var border = new Border
        {
            Child = link,
            Padding = new Thickness(6, 3, 6, 3),
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(badge.Background),
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (badge.HasBorder)
        {
            border.BorderBrush = Application.Current.Resources["AppSectionBorderBrush"] as Brush;
            border.BorderThickness = new Thickness(1);
        }

        return border;
    }

    private void ForecastPeriod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ForecastDayItem day } || !day.OpensHourlyForecast)
            return;
        if (_vm is null || _vm.HourlyNext12.Count == 0)
            return;

        var win = new HourlyForecastWindow(_vm.HourlyNext12, _vm.Location.TabLabel);
        win.Activate();
    }

    private void SyncErrorInfo()
    {
        if (_vm is null)
            return;

        var has = _vm.HasError;
        ErrorInfo.IsOpen = has;
        ErrorInfo.Message = has ? _vm.ErrorBanner : string.Empty;
    }

    private void SyncPressureArrow()
    {
        if (_vm is null)
            return;

        var cc = _vm.CurrentConditions;
        var arrow = cc.PressureArrow ?? "";
        PressureArrowBlock.Text = arrow;
        PressureArrowBlock.Visibility = string.IsNullOrEmpty(arrow)
            ? Visibility.Collapsed
            : Visibility.Visible;

        StopPressureBlink();

        var bodyBrush = Application.Current.Resources["AppBodyTextBrush"] as Brush;
        var redBrush = Application.Current.Resources["AppAlertRedBrush"] as Brush;
        PressureArrowBlock.Foreground = bodyBrush;
        PressureArrowBlock.Opacity = 1;

        switch (cc.PressureTrend)
        {
            case PressureTrendKind.FallingMild:
                StartPressureBlink(TimeSpan.FromMilliseconds(900));
                break;
            case PressureTrendKind.FallingModerate:
                StartPressureBlink(TimeSpan.FromMilliseconds(450));
                break;
            case PressureTrendKind.FallingSevere:
                if (redBrush is not null)
                    PressureArrowBlock.Foreground = redBrush;
                StartPressureBlink(TimeSpan.FromMilliseconds(450));
                break;
        }
    }

    private void StartPressureBlink(TimeSpan interval)
    {
        _pressureBlinkTimer = new DispatcherTimer { Interval = interval };
        var visible = true;
        _pressureBlinkTimer.Tick += (_, _) =>
        {
            visible = !visible;
            PressureArrowBlock.Opacity = visible ? 1.0 : 0.12;
        };
        _pressureBlinkTimer.Start();
    }

    private void StopPressureBlink()
    {
        if (_pressureBlinkTimer is null)
            return;

        _pressureBlinkTimer.Stop();
        _pressureBlinkTimer = null;
        PressureArrowBlock.Opacity = 1.0;
    }

    private Task RestartRadarCarouselAsync() => NavigateMapAsync();

    private async Task NavigateMapAsync()
    {
        if (_vm is null)
            return;

        try
        {
            await NavigateMapContentAsync().ConfigureAwait(true);
        }
        catch
        {
            await Task.Delay(250).ConfigureAwait(true);
            try
            {
                await NavigateMapContentAsync().ConfigureAwait(true);
            }
            catch
            {
                // ignored
            }
        }
    }

    private async Task NavigateMapContentAsync()
    {
        if (_vm is null)
            return;

        _heldRadarStream?.Dispose();
        _heldRadarStream = null;
        MapRasterImage.Source = null;
        _loadedRadarUrl = null;
        RadarBaseMapImage.Source = null;
        RadarBaseMapImage.Visibility = Visibility.Collapsed;
        RadarLocationDot.Visibility = Visibility.Collapsed;
        _loadedBaseMapUrl = null;
        _radarPixelWidth = 0;
        _radarPixelHeight = 0;
        _radarSiteLat = null;
        _radarSiteLon = null;
        _radarSiteIdLoaded = null;

        _radarFrames = BuildRadarFrames();
        if (_radarFrames.Count == 0)
        {
            _radarAvailable = false;
            StopRadarFlipTimer();
            MapRasterImage.Visibility = Visibility.Collapsed;
            RadarPlaceholder.Visibility = Visibility.Visible;
            RadarViewHint.Text = string.Empty;
            return;
        }

        _radarAvailable = true;
        RadarPlaceholder.Visibility = Visibility.Collapsed;
        MapRasterImage.Visibility = Visibility.Visible;

        await EnsureRadarSiteCoordinatesAsync().ConfigureAwait(true);

        _radarFrameIndex = 0;
        await ShowRadarFrameAsync(_radarFrames[0]).ConfigureAwait(true);

        if (_radarFrames.Count > 1)
            StartRadarFlipTimer();
        else
            StopRadarFlipTimer();
    }

    private List<RadarFrame> BuildRadarFrames()
    {
        var frames = new List<RadarFrame>();
        if (_vm is null)
            return frames;

        if (MapUrlBuilder.TryBuildRegionalRadarUris(_vm.Location) is { } regional)
        {
            frames.Add(new RadarFrame(
                RadarFrameKind.NwsRegional,
                regional.Radar.AbsoluteUri,
                "Regional view",
                regional.BaseMap.AbsoluteUri));
        }

        var nws = MapUrlBuilder.TryBuildNwsRadarUri(_vm.Location);
        if (nws is not null)
            frames.Add(new RadarFrame(RadarFrameKind.NwsZoomed, nws.AbsoluteUri, "Local zoom"));

        var n = 1;
        foreach (var url in _vm.Location.CustomRadarImageUrls)
        {
            frames.Add(new RadarFrame(RadarFrameKind.Custom, url, $"Custom {n}"));
            n++;
        }

        return frames;
    }

    private void StartRadarFlipTimer()
    {
        if (!_radarAvailable || _radarFrames.Count <= 1)
            return;

        StopRadarFlipTimer();

        _radarFlipTimer = new DispatcherTimer
        {
            Interval = App.Current.Locations.Settings.RadarFlipInterval,
        };
        _radarFlipTimer.Tick += OnRadarFlipTick;
        _radarFlipTimer.Start();
    }

    private void OnRadarFlipTick(object? sender, object e)
    {
        if (_radarFrames.Count <= 1)
            return;

        _radarFrameIndex = (_radarFrameIndex + 1) % _radarFrames.Count;
        _ = ShowRadarFrameAsync(_radarFrames[_radarFrameIndex]);
    }

    private void StopRadarFlipTimer()
    {
        if (_radarFlipTimer is null)
            return;

        _radarFlipTimer.Tick -= OnRadarFlipTick;
        _radarFlipTimer.Stop();
        _radarFlipTimer = null;
    }

    private void ApplyCurrentRadarFramePresentation()
    {
        if (_radarFrameIndex < 0 || _radarFrameIndex >= _radarFrames.Count)
            return;

        ApplyRadarFramePresentation(_radarFrames[_radarFrameIndex]);
    }

    private async Task EnsureRadarSiteCoordinatesAsync()
    {
        if (_vm is null)
            return;

        var id = _vm.Location.NwsRadarStation;
        if (string.IsNullOrWhiteSpace(id))
            return;

        var normalized = id.Trim().ToUpperInvariant();

        // Prefer persisted site coords so local zoom can pan to the zip/location immediately.
        if (_vm.Location.NwsRadarStationLat is double savedLat
            && _vm.Location.NwsRadarStationLon is double savedLon
            && IsPlausibleRadarCoordinate(savedLat, savedLon)
            && string.Equals(_vm.Location.NwsRadarStation, id, StringComparison.OrdinalIgnoreCase))
        {
            _radarSiteIdLoaded = normalized;
            _radarSiteLat = savedLat;
            _radarSiteLon = savedLon;
            return;
        }

        if (string.Equals(_radarSiteIdLoaded, normalized, StringComparison.OrdinalIgnoreCase)
            && _radarSiteLat is double existingLat
            && _radarSiteLon is double existingLon
            && IsPlausibleRadarCoordinate(existingLat, existingLon))
            return;

        _radarSiteIdLoaded = normalized;
        var coords = await App.Current.NwsRadarStations.TryGetCoordinatesAsync(normalized)
            .ConfigureAwait(true);
        if (coords is { } c && IsPlausibleRadarCoordinate(c.Lat, c.Lon))
        {
            _radarSiteLat = c.Lat;
            _radarSiteLon = c.Lon;
            _vm.Location.NwsRadarStationLat = c.Lat;
            _vm.Location.NwsRadarStationLon = c.Lon;
            try
            {
                await App.Current.Locations.SaveAsync(raiseChanged: false).ConfigureAwait(true);
            }
            catch
            {
                // Non-fatal — zoom still works for this session.
            }
        }
        else
        {
            _radarSiteLat = null;
            _radarSiteLon = null;
        }
    }

    private static bool IsPlausibleRadarCoordinate(double lat, double lon) =>
        lat is >= 15 and <= 72 && lon is >= -180 and <= -50;

    private async Task ShowRadarFrameAsync(RadarFrame frame)
    {
        if (!_radarAvailable)
            return;

        try
        {
            if (frame.Kind == RadarFrameKind.NwsZoomed)
                await EnsureRadarSiteCoordinatesAsync().ConfigureAwait(true);

            if (frame.BaseMapUrl is { } baseMapUrl
                && !string.Equals(_loadedBaseMapUrl, baseMapUrl, StringComparison.OrdinalIgnoreCase))
            {
                RadarBaseMapImage.Source = new BitmapImage(new Uri(baseMapUrl));
                _loadedBaseMapUrl = baseMapUrl;
            }

            var dark = AppTheme.IsDark(App.Current.Locations.Settings);
            var recolorDark = dark && frame.Kind == RadarFrameKind.NwsZoomed;
            var loadKey = recolorDark ? frame.ImageUrl + "#dark" : frame.ImageUrl;
            if (!string.Equals(_loadedRadarUrl, loadKey, StringComparison.OrdinalIgnoreCase))
            {
                var url = AppendCacheBuster(new Uri(frame.ImageUrl));
                await LoadRadarImageAsync(url, recolorDark).ConfigureAwait(true);
                _loadedRadarUrl = loadKey;
            }

            ApplyRadarFramePresentation(frame);
        }
        catch
        {
            MapRasterImage.Visibility = Visibility.Collapsed;
            RadarBaseMapImage.Visibility = Visibility.Collapsed;
            RadarLocationDot.Visibility = Visibility.Collapsed;
            RadarPlaceholder.Visibility = Visibility.Visible;
        }
    }

    private void ApplyRadarFramePresentation(RadarFrame frame)
    {
        if (!_radarAvailable || MapRasterImage.Source is null)
            return;

        MapRasterImage.Visibility = Visibility.Visible;
        RadarPlaceholder.Visibility = Visibility.Collapsed;
        RadarBaseMapImage.Visibility = frame.BaseMapUrl is not null ? Visibility.Visible : Visibility.Collapsed;
        RadarLocationDot.Visibility = frame.Kind switch
        {
            RadarFrameKind.NwsRegional => Visibility.Visible,
            RadarFrameKind.NwsZoomed when HasRadarSiteCoordinates => Visibility.Visible,
            _ => Visibility.Collapsed,
        };

        if (frame.Kind == RadarFrameKind.NwsZoomed)
        {
            var w = RadarImageHost.ActualWidth;
            var h = RadarImageHost.ActualHeight;
            if (w <= 0 || h <= 0)
                return;

            var pw = _radarPixelWidth;
            var ph = _radarPixelHeight;
            if (pw <= 0 || ph <= 0)
            {
                if (MapRasterImage.Source is BitmapImage bmp && bmp.PixelWidth > 0 && bmp.PixelHeight > 0)
                {
                    pw = bmp.PixelWidth;
                    ph = bmp.PixelHeight;
                }
                else
                {
                    return;
                }
            }

            var (srcX, srcY) = ResolveZoomSourcePixels(pw, ph);

            // Size + margin placement (no RenderTransform): source focus lands on host center.
            var layout = NwsRadarLocalZoom.LayoutZoomedImage(
                w, h, pw, ph, srcX, srcY, RadarZoomScale);

            MapRasterImage.RenderTransform = null;
            MapRasterImage.Stretch = Stretch.Fill;
            MapRasterImage.HorizontalAlignment = HorizontalAlignment.Left;
            MapRasterImage.VerticalAlignment = VerticalAlignment.Top;
            MapRasterImage.Width = layout.Width;
            MapRasterImage.Height = layout.Height;
            MapRasterImage.Margin = new Thickness(layout.MarginLeft, layout.MarginTop, 0, 0);
        }
        else
        {
            MapRasterImage.Width = double.NaN;
            MapRasterImage.Height = double.NaN;
            MapRasterImage.Margin = new Thickness(0);
            MapRasterImage.RenderTransform = null;
            MapRasterImage.HorizontalAlignment = HorizontalAlignment.Center;
            MapRasterImage.VerticalAlignment = VerticalAlignment.Center;
            MapRasterImage.Stretch = Stretch.UniformToFill;
            UpdateRadarHostHeight();
        }

        RadarViewHint.Text = frame.Hint;
    }

    private bool HasRadarSiteCoordinates =>
        _radarSiteLat is double lat && _radarSiteLon is double lon && IsPlausibleRadarCoordinate(lat, lon);

    private (double X, double Y) ResolveZoomSourcePixels(int pw, int ph)
    {
        if (_vm is not null && HasRadarSiteCoordinates)
        {
            return NwsRadarLocalZoom.FocusInSourcePixels(
                pw,
                ph,
                _vm.Location.Latitude,
                _vm.Location.Longitude,
                _radarSiteLat!.Value,
                _radarSiteLon!.Value);
        }

        // Without site coords we can only center the radar disk (not the zip).
        return NwsRadarLocalZoom.RadarDiskCenterPixels(pw, ph);
    }

    private void UpdateRadarHostHeight()
    {
        var w = RadarImageHost.ActualWidth;
        if (w <= 0 || double.IsNaN(w))
            return;

        var target = Math.Round(Math.Clamp(w / 1.08, 120, 460));

        if (double.IsNaN(RadarImageHost.Height) || Math.Abs(RadarImageHost.Height - target) > 0.5)
            RadarImageHost.Height = target;
    }

    private void UpdateRadarClip()
    {
        var w = RadarImageHost.ActualWidth;
        var h = RadarImageHost.ActualHeight;
        if (w <= 0 || h <= 0)
            return;

        RadarImageHost.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
    }

    private static string AppendCacheBuster(Uri uri)
    {
        var url = uri.AbsoluteUri;
        return url + (uri.Query.Length > 0 ? "&" : "?") + "cb=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    private async Task LoadRadarImageAsync(string url, bool recolorForDarkMode)
    {
        _heldRadarStream?.Dispose();
        _heldRadarStream = null;
        MapRasterImage.Source = null;

        var bytes = await App.Current.Http.Client.GetByteArrayAsync(url).ConfigureAwait(true);
        if (bytes.Length == 0)
            throw new InvalidOperationException("Empty radar image.");

        if (recolorForDarkMode)
        {
            try
            {
                bytes = await Task.Run(() => NwsRadarDarkRecolor.Recolor(bytes)).ConfigureAwait(true);
            }
            catch
            {
                // Keep the original GIF if recolor fails.
            }
        }

        var ras = new InMemoryRandomAccessStream();
        using (var output = ras.GetOutputStreamAt(0))
        {
            using var writer = new DataWriter(output);
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            await output.FlushAsync();
        }

        ras.Seek(0);
        _heldRadarStream = ras;

        var bmp = new BitmapImage();
        bmp.SetSource(ras);
        MapRasterImage.Source = bmp;
        bmp.ImageOpened += (_, _) =>
        {
            _radarPixelWidth = bmp.PixelWidth;
            _radarPixelHeight = bmp.PixelHeight;
            UpdateRadarHostHeight();
            ApplyCurrentRadarFramePresentation();
            UpdateRadarClip();
            NotifyContentLayoutChanged();
        };
    }
}
