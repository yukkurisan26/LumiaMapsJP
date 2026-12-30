using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Geolocation;
using Windows.Foundation;
using Windows.Media.SpeechSynthesis;
using Windows.System;
using Windows.System.Display;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Maps;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace LumiaMapsJP
{
    public sealed partial class MainPage : Page
    {
        private readonly MapSearchService _search = new MapSearchService();
        private CancellationTokenSource _searchCts;
        private BasicGeoposition _currentPos = new BasicGeoposition { Latitude = 35.681236, Longitude = 139.767125 };
        private bool _hasGps;
        private PlaceResult _selectedPlace;
        private MapIcon _myPin;
        private MapIcon _targetPin;
        private MapPolyline _routeLine;
        private RouteResult _activeRoute;
        private bool _activeRouteWalking;
        private bool _navigating;
        private bool _voiceEnabled = true;
        private bool _arrivedAnnounced;
        private int _lastAnnouncedTurnIdx = -1;
        private int _offRouteCount;
        private bool _rerouting;
        private Geolocator _navGeo;
        private DisplayRequest _displayRequest;
        private MediaElement _ttsPlayer;
        private SpeechSynthesizer _tts;
        private int _layerIndex;

        private static readonly string[] LayerNames = { "地図", "航空", "渋滞" };
        private static readonly string[] LayerUrls =
        {
            "https://mt1.google.com/vt/lyrs=m&hl=ja&x={x}&y={y}&z={zoomlevel}",
            "https://mt1.google.com/vt/lyrs=y&hl=ja&x={x}&y={y}&z={zoomlevel}",
            "https://mt1.google.com/vt/lyrs=m,traffic&hl=ja&x={x}&y={y}&z={zoomlevel}"
        };

        public MainPage()
        {
            this.InitializeComponent();
            ApplyTileLayer(0);
            Map.Center = new Geopoint(_currentPos);
            Map.ZoomLevel = 13;
            _ = MapSearchService.EnsureBundledKeysAsync();
            _ = TryLocateAsync(false);
        }

        private void ApplyTileLayer(int index)
        {
            _layerIndex = index % LayerUrls.Length;
            LayerLabel.Text = LayerNames[_layerIndex];
            Map.TileSources.Clear();
            var src = new HttpMapTileDataSource(LayerUrls[_layerIndex]);
            src.AllowCaching = true;
            var tileLayer = new MapTileSource(src)
            {
                Layer = MapTileLayer.BackgroundReplacement,
                IsFadingEnabled = false,
                ZIndex = 0
            };
            Map.TileSources.Add(tileLayer);
        }

        private async Task TryLocateAsync(bool moveCamera)
        {
            try
            {
                var access = await Geolocator.RequestAccessAsync();
                if (access != GeolocationAccessStatus.Allowed)
                {
                    if (moveCamera) ShowBanner("位置情報が許可されていません。", false);
                    return;
                }
                var geo = new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
                var pos = await geo.GetGeopositionAsync(TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(10));
                _currentPos = pos.Coordinate.Point.Position;
                _hasGps = true;
                UpdateMyPin();
                if (moveCamera)
                    await Map.TrySetViewAsync(new Geopoint(_currentPos), Math.Max(Map.ZoomLevel, 15));
            }
            catch
            {
                if (moveCamera) ShowBanner("現在地を取得できませんでした。", false);
            }
        }

        private void UpdateMyPin()
        {
            if (_myPin != null) Map.MapElements.Remove(_myPin);
            _myPin = new MapIcon
            {
                Location = new Geopoint(_currentPos),
                NormalizedAnchorPoint = new Point(0.5, 0.5),
                Title = "現在地",
                ZIndex = 5
            };
            Map.MapElements.Add(_myPin);
        }

        private void ShowPlacePin(PlaceResult place)
        {
            if (_targetPin != null) Map.MapElements.Remove(_targetPin);
            _targetPin = new MapIcon
            {
                Location = new Geopoint(new BasicGeoposition { Latitude = place.Latitude, Longitude = place.Longitude }),
                NormalizedAnchorPoint = new Point(0.5, 1.0),
                Title = place.Name ?? "",
                ZIndex = 10
            };
            Map.MapElements.Add(_targetPin);
        }

        private void ShowBanner(string text, bool showClear, bool showStartNav = false)
        {
            BannerText.Text = text ?? "";
            BannerClearButton.Visibility = showClear ? Visibility.Visible : Visibility.Collapsed;
            StartNavButton.Visibility = showStartNav ? Visibility.Visible : Visibility.Collapsed;
            BannerBorder.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void RunSearchAsync()
        {
            string q = (SearchBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(q))
            {
                ResultsPanel.Visibility = Visibility.Collapsed;
                return;
            }
            var direct = MapSearchService.TryParseDirectLocation(q);
            if (direct != null)
            {
                var refPosDirect = _hasGps ? _currentPos : Map.Center.Position;
                direct.DistanceKm = MapSearchService.HaversineKm(refPosDirect.Latitude, refPosDirect.Longitude, direct.Latitude, direct.Longitude);
                ResultsPanel.Visibility = Visibility.Collapsed;
                ShowBanner("指定座標にピンを表示しました。", false);
                SelectPlace(direct);
                await Map.TrySetViewAsync(new Geopoint(new BasicGeoposition { Latitude = direct.Latitude, Longitude = direct.Longitude }), 17);
                return;
            }

            if (_searchCts != null) _searchCts.Cancel();
            _searchCts = new CancellationTokenSource();
            var ct = _searchCts.Token;

            var refPos = _hasGps ? _currentPos : Map.Center.Position;
            ShowBanner("「" + q + "」を検索中…", false);
            ResultsPanel.Visibility = Visibility.Collapsed;

            try
            {
                var results = await _search.SearchAsync(q, refPos.Latitude, refPos.Longitude, ct);
                if (ct.IsCancellationRequested) return;
                if (results.Count == 0)
                {
                    string extra = string.IsNullOrEmpty(MapSearchService.LastYahooError)
                        ? ""
                        : ("（" + MapSearchService.LastYahooError + "）");
                    ShowBanner("見つかりませんでした。" + extra, false);
                    return;
                }
                ResultsList.ItemsSource = results;
                ResultsPanel.Visibility = Visibility.Visible;
                ShowBanner("", false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                ShowBanner("検索エラー: " + ex.Message, false);
            }
        }

        private void SearchButton_Click(object sender, RoutedEventArgs e) { RunSearchAsync(); }

        private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                RunSearchAsync();
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ClearButton.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Text = "";
            ResultsPanel.Visibility = Visibility.Collapsed;
            ShowBanner("", false);
        }

        private async void ResultsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            var place = e.ClickedItem as PlaceResult;
            if (place == null) return;
            ResultsPanel.Visibility = Visibility.Collapsed;
            SelectPlace(place);
            await Map.TrySetViewAsync(new Geopoint(new BasicGeoposition { Latitude = place.Latitude, Longitude = place.Longitude }), 16);
        }

        private void SelectPlace(PlaceResult place)
        {
            _selectedPlace = place;
            ShowPlacePin(place);
            PlaceTitle.Text = place.Name ?? "";
            string meta = string.IsNullOrEmpty(place.DistanceLabel) ? "" : ("  (" + place.DistanceLabel + ")");
            PlaceAddress.Text = (place.Address ?? "") + meta;
            PlaceCard.Visibility = Visibility.Visible;
        }

        private void ClosePlaceCard_Click(object sender, RoutedEventArgs e)
        {
            PlaceCard.Visibility = Visibility.Collapsed;
        }

        private void Map_MapTapped(MapControl sender, MapInputEventArgs args)
        {
            ResultsPanel.Visibility = Visibility.Collapsed;
        }

        private async void Map_MapHolding(MapControl sender, MapInputEventArgs args)
        {
            if (args.Location == null) return;
            var pos = args.Location.Position;
            ShowBanner("住所を取得中…", false);
            var place = await _search.ReverseGeocodeAsync(pos.Latitude, pos.Longitude, CancellationToken.None);
            ShowBanner("", false);
            SelectPlace(place);
        }

        private void LayerButton_Click(object sender, RoutedEventArgs e) { ApplyTileLayer(_layerIndex + 1); }

        private async void LocateButton_Click(object sender, RoutedEventArgs e) { await TryLocateAsync(true); }

        private void ZoomIn_Click(object sender, RoutedEventArgs e) { Map.ZoomLevel = Math.Min(20, Map.ZoomLevel + 1); }

        private void ZoomOut_Click(object sender, RoutedEventArgs e) { Map.ZoomLevel = Math.Max(3, Map.ZoomLevel - 1); }

        private void DriveRoute_Click(object sender, RoutedEventArgs e) { _ = DrawRouteAsync(false); }

        private void WalkRoute_Click(object sender, RoutedEventArgs e) { _ = DrawRouteAsync(true); }

        private async Task DrawRouteAsync(bool walking)
        {
            if (_selectedPlace == null) return;
            if (!_hasGps) await TryLocateAsync(false);
            var origin = _hasGps ? _currentPos : Map.Center.Position;
            if (MapSearchService.HaversineKm(origin.Latitude, origin.Longitude, _selectedPlace.Latitude, _selectedPlace.Longitude) < 0.05)
            {
                ShowBanner(_hasGps
                    ? "現在地と目的地が近すぎます。"
                    : "現在地が未取得です。位置情報をオンにして右下の位置ボタンを押してください。", false);
                return;
            }
            ShowBanner("ルートを検索中…", false);
            try
            {
                var route = await _search.GetRouteAsync(origin.Latitude, origin.Longitude, _selectedPlace.Latitude, _selectedPlace.Longitude, walking, CancellationToken.None);
                if (route == null || route.Points.Count < 2)
                {
                    ShowBanner("ルートを取得できませんでした。", false);
                    return;
                }
                if (_routeLine != null) Map.MapElements.Remove(_routeLine);
                _routeLine = new MapPolyline
                {
                    Path = new Geopath(route.Points),
                    StrokeColor = walking ? Color.FromArgb(230, 16, 124, 16) : Color.FromArgb(235, 0, 120, 215),
                    StrokeThickness = 5,
                    StrokeDashed = walking
                };
                Map.MapElements.Add(_routeLine);
                _activeRoute = route;
                _activeRouteWalking = walking;
                ShowBanner(route.Summary, true, true);
                try
                {
                    var box = GeoboundingBox.TryCompute(route.Points);
                    if (box != null)
                        await Map.TrySetViewBoundsAsync(box, new Thickness(40, 120, 40, 160), MapAnimationKind.Bow);
                }
                catch { }
            }
            catch (Exception ex)
            {
                ShowBanner("ルートエラー: " + ex.Message, false);
            }
        }

        private void ClearRouteButton_Click(object sender, RoutedEventArgs e)
        {
            if (_navigating) StopNavigation();
            if (_routeLine != null) { Map.MapElements.Remove(_routeLine); _routeLine = null; }
            _activeRoute = null;
            ShowBanner("", false);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            if (_navigating) StopNavigation();
        }

        private async void StartNavButton_Click(object sender, RoutedEventArgs e)
        {
            if (_activeRoute == null || _activeRoute.Points == null || _activeRoute.Points.Count < 2 || _selectedPlace == null)
                return;
            try
            {
                var access = await Geolocator.RequestAccessAsync();
                if (access != GeolocationAccessStatus.Allowed)
                {
                    ShowBanner("位置情報が許可されていません。", true, true);
                    return;
                }
            }
            catch { }

            _navigating = true;
            _arrivedAnnounced = false;
            _lastAnnouncedTurnIdx = -1;
            _offRouteCount = 0;

            TopSearchArea.Visibility = Visibility.Collapsed;
            ResultsPanel.Visibility = Visibility.Collapsed;
            PlaceCard.Visibility = Visibility.Collapsed;
            BottomCommandBar.Visibility = Visibility.Collapsed;
            NavTopBanner.Visibility = Visibility.Visible;
            NavBottomBar.Visibility = Visibility.Visible;

            try
            {
                if (_displayRequest == null) _displayRequest = new DisplayRequest();
                _displayRequest.RequestActive();
            }
            catch { }

            try
            {
                if (_ttsPlayer == null)
                {
                    _ttsPlayer = new MediaElement { AutoPlay = true };
                    var rootGrid = this.Content as Grid;
                    if (rootGrid != null) rootGrid.Children.Add(_ttsPlayer);
                }
            }
            catch { }

            _navGeo = new Geolocator
            {
                DesiredAccuracy = PositionAccuracy.High,
                MovementThreshold = 3,
                ReportInterval = 1000
            };
            _navGeo.PositionChanged += NavGeo_PositionChanged;

            UpdateNavigationUi(_currentPos, double.NaN);
            await Map.TrySetViewAsync(new Geopoint(_currentPos), 18, null, 45, MapAnimationKind.Bow);
            SpeakAsync("案内を開始します。");
        }

        private void StopNavButton_Click(object sender, RoutedEventArgs e)
        {
            StopNavigation();
        }

        private void StopNavigation()
        {
            _navigating = false;
            if (_navGeo != null)
            {
                _navGeo.PositionChanged -= NavGeo_PositionChanged;
                _navGeo = null;
            }
            try
            {
                if (_displayRequest != null) _displayRequest.RequestRelease();
            }
            catch { }

            NavTopBanner.Visibility = Visibility.Collapsed;
            NavBottomBar.Visibility = Visibility.Collapsed;
            BottomCommandBar.Visibility = Visibility.Visible;
            TopSearchArea.Visibility = Visibility.Visible;
            if (_selectedPlace != null) PlaceCard.Visibility = Visibility.Visible;
            if (_activeRoute != null) ShowBanner(_activeRoute.Summary, true, true);
            _ = Map.TrySetViewAsync(new Geopoint(_currentPos), Math.Min(Map.ZoomLevel, 16), 0, 0, MapAnimationKind.Bow);
        }

        private void VoiceToggleButton_Click(object sender, RoutedEventArgs e)
        {
            _voiceEnabled = !_voiceEnabled;
            VoiceToggleButton.Content = _voiceEnabled ? "\uE767" : "\uE74F";
        }

        private async void NavGeo_PositionChanged(Geolocator sender, PositionChangedEventArgs args)
        {
            if (!_navigating || args.Position == null) return;
            var pos = args.Position.Coordinate.Point.Position;
            double heading = args.Position.Coordinate.Heading ?? double.NaN;
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!_navigating) return;
                _currentPos = pos;
                _hasGps = true;
                UpdateMyPin();
                UpdateNavigationUi(pos, heading);
            });
        }

        private void UpdateNavigationUi(BasicGeoposition pos, double heading)
        {
            if (_activeRoute == null || _activeRoute.Points == null || _activeRoute.Points.Count < 2) return;
            var pts = _activeRoute.Points;

            // Find closest route vertex
            int closestIdx = 0;
            double minDistM = double.MaxValue;
            for (int i = 0; i < pts.Count; i++)
            {
                double d = MapSearchService.HaversineKm(pos.Latitude, pos.Longitude, pts[i].Latitude, pts[i].Longitude) * 1000.0;
                if (d < minDistM) { minDistM = d; closestIdx = i; }
            }

            // Remaining distance along polyline
            double remainingM = minDistM;
            for (int i = closestIdx; i < pts.Count - 1; i++)
                remainingM += MapSearchService.HaversineKm(pts[i].Latitude, pts[i].Longitude, pts[i + 1].Latitude, pts[i + 1].Longitude) * 1000.0;

            double destDistM = MapSearchService.HaversineKm(pos.Latitude, pos.Longitude, pts[pts.Count - 1].Latitude, pts[pts.Count - 1].Longitude) * 1000.0;
            if (destDistM < 25)
            {
                NavArrowText.Text = "◎";
                NavDistanceText.Text = "到着";
                NavInstructionText.Text = "目的地付近に到着しました";
                NavEtaText.Text = "到着";
                NavRemainingText.Text = "残り " + ((int)Math.Round(destDistM)) + " m";
                if (!_arrivedAnnounced)
                {
                    _arrivedAnnounced = true;
                    SpeakAsync("目的地に到着しました。案内を終了します。");
                }
                return;
            }

            // Estimate ETA based on original route average speed
            double avgSpeedMps = _activeRoute.DurationSeconds > 1 && _activeRoute.DistanceMeters > 1
                ? _activeRoute.DistanceMeters / _activeRoute.DurationSeconds
                : (_activeRouteWalking ? 1.3 : 9.0);
            int etaMins = Math.Max(1, (int)Math.Round(remainingM / Math.Max(0.8, avgSpeedMps) / 60.0));
            NavEtaText.Text = "残り 約" + (etaMins >= 60 ? ((etaMins / 60) + "時間" + (etaMins % 60) + "分") : (etaMins + "分"));
            NavRemainingText.Text = "残り " + (remainingM < 1000 ? (((int)Math.Round(remainingM)) + " m") : ((remainingM / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " km"));

            // Find next significant turn ahead on the polyline
            int turnIdx = -1;
            string turnText = "直進";
            string turnArrow = "↑";
            double distToTurnM = 0;
            for (int i = Math.Max(1, closestIdx); i < pts.Count - 1; i++)
            {
                distToTurnM += MapSearchService.HaversineKm(pts[i - 1].Latitude, pts[i - 1].Longitude, pts[i].Latitude, pts[i].Longitude) * 1000.0;
                double b1 = BearingDeg(pts[i - 1], pts[i]);
                double b2 = BearingDeg(pts[i], pts[i + 1]);
                double diff = NormalizeAngle(b2 - b1);
                if (Math.Abs(diff) >= 35)
                {
                    turnIdx = i;
                    if (Math.Abs(diff) >= 135) { turnText = "Uターン"; turnArrow = "↩"; }
                    else if (diff >= 60) { turnText = "右折"; turnArrow = "→"; }
                    else if (diff > 0) { turnText = "やや右へ"; turnArrow = "↗"; }
                    else if (diff <= -60) { turnText = "左折"; turnArrow = "←"; }
                    else { turnText = "やや左へ"; turnArrow = "↖"; }
                    break;
                }
            }

            if (turnIdx < 0)
            {
                NavArrowText.Text = "↑";
                NavDistanceText.Text = FormatDist(remainingM);
                NavInstructionText.Text = "このまま直進してください";
            }
            else
            {
                NavArrowText.Text = turnArrow;
                NavDistanceText.Text = FormatDist(distToTurnM);
                NavInstructionText.Text = "先で " + turnText;
                if (turnIdx != _lastAnnouncedTurnIdx && distToTurnM <= 120)
                {
                    _lastAnnouncedTurnIdx = turnIdx;
                    SpeakAsync("まもなく " + turnText + " です。");
                }
            }

            // Follow camera (rotate heading along movement or next route segment)
            double camHeading = !double.IsNaN(heading) && !double.IsInfinity(heading)
                ? heading
                : (closestIdx < pts.Count - 1 ? BearingDeg(pts[closestIdx], pts[closestIdx + 1]) : 0);
            _ = Map.TrySetViewAsync(new Geopoint(pos), 18, camHeading, 45, MapAnimationKind.Linear);

            // Auto-reroute if drifted > 60m off route twice in a row
            if (minDistM > 60 && !_rerouting)
            {
                _offRouteCount++;
                if (_offRouteCount >= 2)
                {
                    _offRouteCount = 0;
                    _ = RerouteAsync(pos);
                }
            }
            else
            {
                _offRouteCount = 0;
            }
        }

        private async Task RerouteAsync(BasicGeoposition pos)
        {
            if (_selectedPlace == null) return;
            _rerouting = true;
            try
            {
                var updated = await _search.GetRouteAsync(pos.Latitude, pos.Longitude, _selectedPlace.Latitude, _selectedPlace.Longitude, _activeRouteWalking, CancellationToken.None);
                if (updated != null && updated.Points.Count >= 2 && _navigating)
                {
                    _activeRoute = updated;
                    _lastAnnouncedTurnIdx = -1;
                    if (_routeLine != null) Map.MapElements.Remove(_routeLine);
                    _routeLine = new MapPolyline
                    {
                        Path = new Geopath(updated.Points),
                        StrokeColor = _activeRouteWalking ? Color.FromArgb(230, 16, 124, 16) : Color.FromArgb(235, 0, 120, 215),
                        StrokeThickness = 5,
                        StrokeDashed = _activeRouteWalking
                    };
                    Map.MapElements.Add(_routeLine);
                    SpeakAsync("ルートを再検索しました。");
                }
            }
            catch { }
            finally { _rerouting = false; }
        }

        private async void SpeakAsync(string text)
        {
            if (!_voiceEnabled || string.IsNullOrEmpty(text) || _ttsPlayer == null) return;
            try
            {
                if (_tts == null)
                {
                    _tts = new SpeechSynthesizer();
                    foreach (var v in SpeechSynthesizer.AllVoices)
                    {
                        if (v.Language.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
                        {
                            _tts.Voice = v;
                            break;
                        }
                    }
                }
                var stream = await _tts.SynthesizeTextToStreamAsync(text);
                _ttsPlayer.SetSource(stream, stream.ContentType);
                _ttsPlayer.Play();
            }
            catch { }
        }

        private static string FormatDist(double meters)
        {
            if (meters < 1000) return ((int)Math.Round(meters / 10.0) * 10) + " m";
            return (meters / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " km";
        }

        private static double BearingDeg(BasicGeoposition a, BasicGeoposition b)
        {
            double lat1 = a.Latitude * Math.PI / 180.0;
            double lat2 = b.Latitude * Math.PI / 180.0;
            double dLon = (b.Longitude - a.Longitude) * Math.PI / 180.0;
            double y = Math.Sin(dLon) * Math.Cos(lat2);
            double x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon);
            return (Math.Atan2(y, x) * 180.0 / Math.PI + 360.0) % 360.0;
        }

        private static double NormalizeAngle(double deg)
        {
            while (deg > 180.0) deg -= 360.0;
            while (deg < -180.0) deg += 360.0;
            return deg;
        }

        private async void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            await MapSearchService.EnsureBundledKeysAsync();
            bool hasBundled = MapSearchService.HasBundledYahooClientId();
            string customYahoo = MapSearchService.GetCustomYahooClientId();
            string yahooStatus = !string.IsNullOrEmpty(customYahoo)
                ? "カスタム Yahoo! Client ID を使用中"
                : (hasBundled ? "内蔵 Yahoo! Client ID を使用中" : "Yahoo! Client ID 未設定");
            if (!string.IsNullOrEmpty(MapSearchService.LastYahooError))
                yahooStatus += "（直近: " + MapSearchService.LastYahooError + "）";

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = "現在: " + yahooStatus + "\nYahoo!＋Photon＋国土地理院＋OSM 日本語で検索します。\n「緯度, 経度」の直接入力にも対応しています。",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 10)
            });
            panel.Children.Add(new TextBlock { Text = "Yahoo! Client ID（空欄なら内蔵IDを使用）", FontSize = 12, Margin = new Thickness(0, 0, 0, 3) });
            var yahooBox = new TextBox
            {
                PlaceholderText = hasBundled ? "内蔵IDを使用中（上書きしたい場合のみ入力）" : "Yahoo! デベロッパーズ Client ID",
                Text = customYahoo
            };
            panel.Children.Add(yahooBox);

            var dlg = new ContentDialog
            {
                Title = "検索設定",
                Content = panel,
                PrimaryButtonText = "保存",
                SecondaryButtonText = "閉じる",
                RequestedTheme = ElementTheme.Dark
            };
            if (await dlg.ShowAsync() == ContentDialogResult.Primary)
            {
                MapSearchService.SetYahooClientId(yahooBox.Text);
                bool yahooActive = !string.IsNullOrWhiteSpace(yahooBox.Text) || hasBundled;
                ShowBanner(yahooActive ? "Yahoo! 検索を有効化しました" : "無料日本語検索モード", false);
            }
        }
    }
}
