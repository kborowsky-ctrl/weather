using System.Collections.Generic;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WeatherWizard.Models;
using WeatherWizard.Services;
using WeatherWizard.ViewModels;

namespace WeatherWizard.Views;

public sealed partial class MainPage : Page
{
    private readonly Dictionary<Guid, LocationWeatherViewModel> _viewModels = new();
    private DispatcherTimer? _refreshTimer;
    private DispatcherTimer? _themeTimer;
    private bool _handlersWired;

    public MainPage()
    {
        InitializeComponent();
        LocationTabs.SelectionChanged += (_, _) => RequestFitMainWindowHeight();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        AppTheme.Apply(App.Current.Locations.Settings);
        RequestFitMainWindowHeight();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_handlersWired)
            return;

        _handlersWired = true;
        App.Current.Locations.Changed += OnLocationsChanged;
        RebuildTabs();
        RestartRefreshTimer();
        RestartThemeTimer();
        _ = RefreshAllAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Current.Locations.Changed -= OnLocationsChanged;
        _handlersWired = false;
        if (_refreshTimer is not null)
        {
            _refreshTimer.Tick -= OnRefreshTick;
            _refreshTimer.Stop();
            _refreshTimer = null;
        }

        StopThemeTimer();
    }

    private void OnLocationsChanged(object? sender, EventArgs e)
    {
        _ = DispatcherQueue.TryEnqueue(async () =>
        {
            RebuildTabs();
            RestartRefreshTimer();
            RestartThemeTimer();
            await RefreshAllAsync();
        });
    }

    private void RestartRefreshTimer()
    {
        if (_refreshTimer is not null)
        {
            _refreshTimer.Tick -= OnRefreshTick;
            _refreshTimer.Stop();
        }

        _refreshTimer = new DispatcherTimer
        {
            Interval = App.Current.Locations.Settings.RefreshInterval,
        };
        _refreshTimer.Tick += OnRefreshTick;
        _refreshTimer.Start();
    }

    private void RestartThemeTimer()
    {
        StopThemeTimer();
        if (!AppTheme.IsAuto(App.Current.Locations.Settings))
            return;

        _themeTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _themeTimer.Tick += OnThemeTick;
        _themeTimer.Start();
    }

    private void StopThemeTimer()
    {
        if (_themeTimer is null)
            return;

        _themeTimer.Tick -= OnThemeTick;
        _themeTimer.Stop();
        _themeTimer = null;
    }

    private void OnThemeTick(object? sender, object e)
    {
        if (!AppTheme.IsAuto(App.Current.Locations.Settings))
        {
            StopThemeTimer();
            return;
        }

        if (AppTheme.Apply(App.Current.Locations.Settings))
            RequestRefresh(); // radar recolor / chrome when crossing sunrise/sunset
    }

    private void OnRefreshTick(object? sender, object e)
    {
        _ = RefreshAllAsync();
    }

    private void RebuildTabs()
    {
        var app = App.Current;
        var locations = app.Locations.Settings.Locations;

        var keep = locations.Select(l => l.Id).ToHashSet();
        foreach (var id in _viewModels.Keys.Where(id => !keep.Contains(id)).ToArray())
        {
            _viewModels.Remove(id);
            app.AlertSpeech.ResetLocation(id);
        }

        LocationTabs.TabItems.Clear();

        if (locations.Count == 0)
        {
            EmptyState.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            return;
        }

        EmptyState.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;

        foreach (var loc in locations)
        {
            var vm = new LocationWeatherViewModel(loc);
            _viewModels[loc.Id] = vm;

            var tab = new TabViewItem
            {
                Header = loc.TabLabel,
                Tag = loc.Id,
                MinHeight = 0,
                IsClosable = true,
            };

            var view = new LocationWeatherView { VerticalAlignment = VerticalAlignment.Top };
            view.ContentLayoutChanged += (_, _) => RequestFitMainWindowHeight();
            view.Attach(vm);
            tab.Content = view;
            LocationTabs.TabItems.Add(tab);
        }
    }

    private async Task RefreshAllAsync()
    {
        var app = App.Current;
        var locations = app.Locations.Settings.Locations;
        if (locations.Count == 0)
            return;

        foreach (var loc in locations)
        {
            if (!_viewModels.TryGetValue(loc.Id, out var vm))
                continue;

            var isFirstLocation = ReferenceEquals(loc, locations[0]);

            try
            {
                var bundle = await app.Forecast.GetForecastAsync(loc.Latitude, loc.Longitude).ConfigureAwait(true);

                NwsPointMetadata? pointMeta = null;
                if (loc.IsUnitedStates)
                {
                    try
                    {
                        pointMeta = await app.NwsPoints.GetPointMetadataAsync(loc.Latitude, loc.Longitude)
                            .ConfigureAwait(true);
                    }
                    catch
                    {
                        pointMeta = null;
                    }
                }

                IReadOnlyList<ForecastDayItem> listDays = bundle.Days;
                if (loc.IsUnitedStates && pointMeta?.GridForecastUri is { } forecastUri)
                {
                    var nwsDays = await app.NwsGridForecast.TryGetForecastDaysAsync(forecastUri).ConfigureAwait(true);
                    if (nwsDays is { Count: > 0 })
                        listDays = nwsDays;
                }

                vm.CurrentConditions = bundle.Current;

                if (isFirstLocation)
                {
                    app.ThemeSunrise = bundle.Current.SunriseToday;
                    app.ThemeSunset = bundle.Current.SunsetToday;
                    if (AppTheme.IsAuto(app.Locations.Settings))
                        AppTheme.Apply(app.Locations.Settings);
                }

                ForecastDayItem.MarkHourlyForecastRow(listDays);

                vm.ForecastDays.Clear();
                foreach (var d in listDays)
                    vm.ForecastDays.Add(d);

                vm.HourlyNext12.Clear();
                foreach (var h in bundle.HourlyNext12)
                    vm.HourlyNext12.Add(h);

                IReadOnlyList<WeatherAlertItem> alerts;
                if (loc.IsUnitedStates)
                    alerts = await app.Nws.GetActiveForPointAsync(loc.Latitude, loc.Longitude).ConfigureAwait(true);
                else
                    alerts = [];

                if (isFirstLocation)
                    App.Current.UpdateTrayWeatherIcon(bundle.Current, alerts.Count > 0);

                if (!loc.IsUnitedStates)
                {
                    vm.AlertSummary = "NWS alerts apply to U.S. locations only.";
                    vm.ActiveAlerts = [];
                    vm.AlertLink = null;
                }
                else if (alerts.Count == 0)
                {
                    vm.AlertSummary = "No active weather alerts.";
                    vm.ActiveAlerts = [];
                    vm.AlertLink = null;
                }
                else
                {
                    vm.AlertSummary = NwsAlertDisplayFormatter.FormatActiveAlerts(alerts);
                    vm.ActiveAlerts = alerts;
                    vm.AlertLink = alerts[0].Link;
                }

                await app.AlertSpeech.OnAlertsUpdatedAsync(loc, alerts).ConfigureAwait(true);

                if (loc.IsUnitedStates)
                {
                    try
                    {
                        var rid = pointMeta?.RadarStation;
                        if (!string.IsNullOrWhiteSpace(rid))
                        {
                            if (!string.Equals(loc.NwsRadarStation, rid, StringComparison.Ordinal))
                            {
                                loc.NwsRadarStation = rid;
                                loc.NwsRadarStationLat = null;
                                loc.NwsRadarStationLon = null;
                            }

                            if (loc.NwsRadarStationLat is null || loc.NwsRadarStationLon is null)
                            {
                                var coords = await app.NwsRadarStations.TryGetCoordinatesAsync(rid)
                                    .ConfigureAwait(true);
                                if (coords is { } c)
                                {
                                    loc.NwsRadarStationLat = c.Lat;
                                    loc.NwsRadarStationLon = c.Lon;
                                }
                            }

                            await app.Locations.SaveAsync(raiseChanged: false).ConfigureAwait(true);
                            vm.RadarStamp++;
                        }
                    }
                    catch
                    {
                        // Keep existing radar station id if the points lookup fails.
                    }

                    await LoadSeasonalOutlookAsync(app, vm, loc).ConfigureAwait(true);
                    await LoadWeekAheadThreatsAsync(app, vm, loc, pointMeta, alerts).ConfigureAwait(true);
                    await LoadPollenAsync(app, vm, loc).ConfigureAwait(true);
                    await LoadAfdImpactAsync(app, vm, pointMeta).ConfigureAwait(true);
                }
                else
                {
                    vm.SeasonalOutlook = null;
                    vm.WeekAheadThreats = null;
                    vm.Pollen = null;
                    vm.AfdImpact = null;
                }

                vm.IsOffline = false;
                vm.LastUpdatedText = $"Updated {DateTime.Now:t}";
                vm.ErrorBanner = string.Empty;
            }
            catch (Exception ex)
            {
                if (NetworkFailure.IsOffline(ex))
                {
                    vm.IsOffline = true;
                    vm.AlertSummary = "No internet connection";
                    vm.ActiveAlerts = [];
                    vm.AlertLink = null;
                    vm.ErrorBanner = string.Empty;
                }
                else
                {
                    vm.IsOffline = false;
                    vm.ErrorBanner = ex.Message;
                }
            }
        }

        RequestFitMainWindowHeight();
    }

    private void RequestFitMainWindowHeight()
    {
        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            App.Current.FitMainWindowToContent());
    }

    /// <summary>Triggers a full refresh (same as the toolbar refresh control).</summary>
    public void RequestRefresh()
    {
        RestartThemeTimer();
        _ = RefreshAllAsync();
    }

    private static async Task LoadSeasonalOutlookAsync(App app, LocationWeatherViewModel vm, SavedLocation loc)
    {
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            var target = SeasonalOutlookWindow.TryGetActiveTarget(today);
            if (target is null)
            {
                vm.SeasonalOutlook = null;
                return;
            }

            // Show from 4 weeks before the season through 2 weeks after issuance.
            // CPC often publishes the season earlier as Lead 2+ (e.g. DJF in mid-October);
            // that early fcst_date must not close the window before Lead-1 timing.
            var snap = await app.CpcSeasonal.TryGetAsync(loc.Latitude, loc.Longitude, target).ConfigureAwait(true);
            if (snap is null)
            {
                vm.SeasonalOutlook = null;
                return;
            }

            var end = target.WindowEnd;
            var issuedPlusTwoWeeks = snap.IssuedOn.AddDays(14);
            if (issuedPlusTwoWeeks > end)
                end = issuedPlusTwoWeeks;

            if (today > end || today < target.WindowStart)
            {
                vm.SeasonalOutlook = null;
                return;
            }

            vm.SeasonalOutlook = snap;
        }
        catch
        {
            vm.SeasonalOutlook = null;
        }
    }

    private static async Task LoadAfdImpactAsync(App app, LocationWeatherViewModel vm, NwsPointMetadata? pointMeta)
    {
        try
        {
            vm.AfdImpact = await app.AfdImpacts.TryGetAsync(pointMeta?.Office).ConfigureAwait(true);
        }
        catch
        {
            vm.AfdImpact = null;
        }
    }

    private static async Task LoadPollenAsync(App app, LocationWeatherViewModel vm, SavedLocation loc)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(loc.PostalCode))
            {
                loc.PostalCode = await app.Pollen.TryResolveZipAsync(loc.Latitude, loc.Longitude)
                    .ConfigureAwait(true);
                if (loc.PostalCode is null)
                {
                    vm.Pollen = null;
                    return;
                }

                await app.Locations.SaveAsync(raiseChanged: false).ConfigureAwait(true);
            }

            var report = await app.Pollen.TryGetAsync(loc.PostalCode).ConfigureAwait(true);
            vm.Pollen = report is { IsElevated: true } ? report : null;
        }
        catch
        {
            vm.Pollen = null;
        }
    }

    private static async Task LoadWeekAheadThreatsAsync(
        App app,
        LocationWeatherViewModel vm,
        SavedLocation loc,
        NwsPointMetadata? pointMeta,
        IReadOnlyList<WeatherAlertItem> alerts)
    {
        try
        {
            vm.WeekAheadThreats = await app.WeekAheadThreats.TryGetAsync(
                loc.Latitude,
                loc.Longitude,
                pointMeta?.Office,
                pointMeta?.ForecastZone,
                pointMeta?.CountyZone,
                alerts).ConfigureAwait(true);
        }
        catch
        {
            vm.WeekAheadThreats = null;
        }
    }

    private async void OnLocationTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab is not TabViewItem tab || tab.Tag is not Guid id)
            return;

        var locations = App.Current.Locations.Settings.Locations;
        var index = locations.FindIndex(l => l.Id == id);
        if (index < 0)
            return;

        locations.RemoveAt(index);
        await App.Current.Locations.SaveAsync().ConfigureAwait(true);
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(SettingsPage));
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        _ = RefreshAllAsync();
    }
}
