using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using JamesDSP.Core;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using MessageBox = System.Windows.MessageBox;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Point = System.Windows.Point;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using TextBox = System.Windows.Controls.TextBox;

namespace JamesDSP.App;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly IpcBridge _ipc = new();
    private readonly PresetManager _presets = new();
    private readonly DeviceProfileManager _deviceProfiles = new();
    private readonly DispatcherTimer _meterTimer;
    private readonly DispatcherTimer _saveDebounce;

    private DspConfigModel _config;
    private DdcDatabase _ddcDb = new();
    private List<DdcEntry> _ddcFiltered = [];
    private List<AudioEndpointInfo> _devices = [];
    private List<(string Name, string FilePath)> _presetItems = [];
    private List<AutoEqSearchResult> _autoEqResults = [];

    private readonly TextBlock[] _eqReadouts = new TextBlock[15];
    private readonly TextBox[] _eqFlexInputs = new TextBox[15];
    private readonly double[] _eqFreqs = (double[])DspConfigModel.DefaultEqFreqs.Clone();
    private readonly double[] _eqGains = new double[15];
    private readonly TextBlock[] _compReadouts = new TextBlock[7];
    private readonly double[] _compGains = new double[7];
    private readonly Dictionary<string, (Slider Sld, TextBlock ValLbl, TextBlock NameLbl, Func<float> Get, Action<float> Set)> _reverbControls = new();
    private readonly List<(System.Windows.Controls.Button Btn, EqPresetDefinition Preset, string Key)> _eqPresetButtons = [];
    private UiPreferences _uiPrefs = new();
    private int _bundledEelCount;
    private TelemetrySnapshot? _lastTelemetry;
    private int _lastConvWaveState; // 0=unloaded, 1=valid, -1=invalid
    private int _lastConvWaveCh;
    private int _lastConvWaveFrames;

    private readonly ParametricEqBandList _peqBands = new();
    private Guid? _editingPeqId;
    private bool _peqTextMode;

    private int _editingGeqIndex = -1;
    private int _geqViewMode; // 0=Nodes, 1=Text, 2=Online AutoEQ

    private float[] _irWavePeaks = [];
    private EelScriptDocument? _currentEelDoc;
    private string _currentEelFile = "";

    private Dictionary<string, (Border Row, Border Indicator, FrameworkElement View)> _navMap = new();

    private int _dragEqIndex = -1;
    private int _dragCompIndex = -1;
    private bool _sidebarCollapsed;
    private string _activeNavKey = "Overview";
    private string _activePresetName = "";
    private string _currentTheme = "lavender";
    private bool _isLightMode;
    private bool _isPureBlack;
    private string _currentBgHex = "#1C1B1F";
    private string _currentFgHex = "#E6E1E5";

    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private bool _isUiReady;
    private bool _suppressUiEvents = true;
    private bool _reallyExit;
    private bool _cachedDllRegistered;
    private int _dllCheckCounter = 40;
    private string _lastDefaultDeviceGuid = "";
    private int _devicePollCounter = 60;

    private UpdateSettings _updateSettings = new();
    private UpdateReleaseInfo? _availableUpdate;
    private CancellationTokenSource? _updateDownloadCts;
    private bool _isCheckingUpdate;
    private bool _isDownloadingUpdate;
    private readonly string _appVersion = UpdateManager.GetCurrentAppVersion();

    private static readonly double[] PlotFreqs = CreateLogFreqs(160, 20.0, 20000.0);

    public MainWindow()
    {
        _config = DspConfigModel.LoadFromFile(JamesDspPaths.AudioConfPath);
        _uiPrefs = UiPreferencesManager.Load();
        _activePresetName = _uiPrefs.ActivePresetName;
        _saveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _saveDebounce.Tick += (_, _) =>
        {
            _saveDebounce.Stop();
            _ipc.PublishConfig(_config);
            SyncActivePresetSelection();
            TxtFooter.Text = Loc.F("S_Footer_Synced", DateTime.Now.ToString("HH:mm:ss"));
        };
        _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _meterTimer.Tick += OnMeterTick;

        InitializeComponent();

        _navMap = new Dictionary<string, (Border, Border, FrameworkElement)>
        {
            ["Overview"] = (NavOverview, IndOverview, ViewOverview),
            ["Comp"] = (NavComp, IndComp, ViewCompander),
            ["Bass"] = (NavBass, IndBass, ViewBassTube),
            ["Eq"] = (NavEq, IndEq, ViewEq),
            ["Peq"] = (NavPeq, IndPeq, ViewPeq),
            ["Geq"] = (NavGeq, IndGeq, ViewGraphicEq),
            ["Ddc"] = (NavDdc, IndDdc, ViewDdc),
            ["Conv"] = (NavConv, IndConv, ViewConvolver),
            ["Live"] = (NavLive, IndLive, ViewLiveprog),
            ["Tube"] = (NavTube, IndTube, ViewBassTube),
            ["Stereo"] = (NavStereo, IndStereo, ViewSpatial),
            ["Crossfeed"] = (NavCrossfeed, IndCrossfeed, ViewSpatial),
            ["Reverb"] = (NavReverb, IndReverb, ViewReverb),
            ["Presets"] = (NavPresets, IndPresets, ViewPresets),
            ["Devices"] = (NavDevices, IndDevices, ViewDevices),
            ["Settings"] = (NavSettings, IndSettings, ViewSettings)
        };

        BuildDynamicControls();
        SetupTrayIcon();
        LoadBundledAssets();
        RefreshPresetList();
        RefreshAudioDevices();
        SyncControlsFromConfig();
        UpdateAllCardVisualStates();
        UpdatePowerPillVisual();
        SelectNav("Overview");

        _suppressUiEvents = false;
        _isUiReady = true;

        RefreshActiveChainOverview();
        UpdateDeviceProfileCard();
        TxtDataDir.Text = Loc.F("S_Settings_DataDir", JamesDspPaths.DataDirectory);
        LoadAndSyncUpdateSettings();
        RefreshLocalizedDynamicText();

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            RedrawEqCurve();
            RedrawCompCurve();
            RedrawGraphicEqCurve();
            RedrawPeqCurve();
            RedrawIrWaveform();
            if (App.StartMinimized)
            {
                Hide();
                TxtFooter.Text = Loc.T("S_Footer_StartedMinimized");
            }
            _ = RunStartupUpdateCheckAsync();
        });

        _meterTimer.Start();

        Closing += (_, e) =>
        {
            if (!_reallyExit)
            {
                e.Cancel = true;
                Hide();
                TxtFooter.Text = Loc.T("S_Footer_Minimized");
            }
        };
        Closed += (_, _) =>
        {
            _meterTimer.Stop();
            _saveDebounce.Stop();
            _updateDownloadCts?.Cancel();
            _updateDownloadCts?.Dispose();
            _trayIcon?.Dispose();
            _ipc.Dispose();
        };
    }

    // ---- Native Windows 11 Titlebar Theme Sync ----
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitlebarTheme(_currentBgHex, _currentFgHex, !_isLightMode);
    }

    private void ApplyTitlebarTheme(string bgHex, string fgHex, bool isDark)
    {
        _currentBgHex = bgHex;
        _currentFgHex = fgHex;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            int dark = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int captionColor = ToColorRef(bgHex);
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            int textColor = ToColorRef(fgHex);
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
        }
        catch { }
    }

    private static int ToColorRef(string hex)
    {
        var c = (Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        return c.R | (c.G << 8) | (c.B << 16);
    }

    private static double[] CreateLogFreqs(int count, double fMin, double fMax)
    {
        var arr = new double[count];
        double ratio = fMax / fMin;
        for (int i = 0; i < count; i++)
            arr[i] = fMin * Math.Pow(ratio, (double)i / (count - 1));
        return arr;
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    // ---- Navigation & Sidebar ----
    private void SelectNav(string key)
    {
        if (!_navMap.ContainsKey(key)) key = "Overview";
        _activeNavKey = key;

        // Deduplicate shared views (Bass+Tube share ViewBassTube; Stereo+Crossfeed share ViewSpatial)
        var targetView = _navMap[key].View;
        foreach (var kv in _navMap)
        {
            bool rowActive = kv.Key == key;
            kv.Value.Indicator.Visibility = rowActive ? Visibility.Visible : Visibility.Hidden;
            if (rowActive) kv.Value.Row.SetResourceReference(Border.BackgroundProperty, "M3CardHeaderActive");
            else kv.Value.Row.Background = System.Windows.Media.Brushes.Transparent;
        }
        foreach (var v in _navMap.Values.Select(x => x.View).Distinct())
        {
            v.Visibility = (v == targetView) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (key == "Eq") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RedrawEqCurve);
        else if (key == "Peq") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RedrawPeqCurve);
        else if (key == "Comp") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RedrawCompCurve);
        else if (key == "Geq") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RedrawGraphicEqCurve);
        else if (key == "Conv") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RedrawIrWaveform);
        else if (key == "Presets") RefreshPresetList();
        else if (key == "Devices") RefreshAudioDevices();
        else if (key == "Overview") { RefreshActiveChainOverview(); UpdateDeviceProfileCard(); }
    }

    private void OnNavRowClick(object sender, MouseButtonEventArgs e)
    {
        if (!_isUiReady || sender is not Border row) return;
        if (e.OriginalSource is DependencyObject dep)
        {
            DependencyObject? cur = dep;
            while (cur != null && cur != row)
            {
                if (cur is System.Windows.Controls.CheckBox) return;
                cur = VisualTreeHelper.GetParent(cur);
            }
        }
        SelectNav(row.Tag?.ToString() ?? "Overview");
    }

    private void OnToggleSidebarClick(object sender, RoutedEventArgs e)
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        ColSidebar.Width = _sidebarCollapsed ? new GridLength(0) : new GridLength(272);
        SidebarPanel.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            RedrawEqCurve();
            RedrawCompCurve();
            RedrawGraphicEqCurve();
            RedrawPeqCurve();
            RedrawIrWaveform();
        });
    }

    private void OnApoBadgeClick(object sender, MouseButtonEventArgs e) => SelectNav("Devices");
    private void OnOpenDevicesFromOverview(object sender, RoutedEventArgs e) => SelectNav("Devices");

    private void OnSidebarSwitchClick(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents || sender is not System.Windows.Controls.CheckBox chk) return;
        bool on = chk.IsChecked == true;
        string tag = chk.Tag?.ToString() ?? "";

        _suppressUiEvents = true;
        try
        {
            switch (tag)
            {
                case "Comp": _config.CompanderEnable = on; ChkCompander.IsChecked = on; break;
                case "Bass": _config.BassEnable = on; ChkBass.IsChecked = on; SetHeaderActiveTint(HdrBass, on); break;
                case "Eq": _config.ToneEnable = on; ChkEq.IsChecked = on; break;
                case "Peq": _config.PeqEnable = on; ChkPeq.IsChecked = on; break;
                case "Geq": _config.GraphicEqEnable = on; ChkGraphicEq.IsChecked = on; break;
                case "Ddc": _config.DdcEnable = on; ChkDdc.IsChecked = on; break;
                case "Conv": _config.ConvolverEnable = on; ChkConvolver.IsChecked = on; break;
                case "Live": _config.LiveprogEnable = on; ChkLiveprog.IsChecked = on; break;
                case "Tube": _config.TubeEnable = on; ChkTube.IsChecked = on; SetHeaderActiveTint(HdrTube, on); break;
                case "Stereo": _config.StereoWideEnable = on; ChkStereoWide.IsChecked = on; SetHeaderActiveTint(HdrStereo, on); break;
                case "Crossfeed": _config.CrossfeedEnable = on; ChkCrossfeed.IsChecked = on; SetHeaderActiveTint(HdrCrossfeed, on); break;
                case "Reverb": _config.ReverbEnable = on; ChkReverb.IsChecked = on; break;
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }

        RefreshActiveChainOverview();
        if (tag == "Live") _ipc.PublishConfig(_config, forceLiveprogReload: true);
        else SchedulePublish();
    }

    private void SyncSidebarSwitches()
    {
        ChkSideComp.IsChecked = _config.CompanderEnable;
        ChkSideBass.IsChecked = _config.BassEnable;
        ChkSideEq.IsChecked = _config.ToneEnable;
        ChkSidePeq.IsChecked = _config.PeqEnable;
        ChkSideGeq.IsChecked = _config.GraphicEqEnable;
        ChkSideDdc.IsChecked = _config.DdcEnable;
        ChkSideConv.IsChecked = _config.ConvolverEnable;
        ChkSideLive.IsChecked = _config.LiveprogEnable;
        ChkSideTube.IsChecked = _config.TubeEnable;
        ChkSideStereo.IsChecked = _config.StereoWideEnable;
        ChkSideCrossfeed.IsChecked = _config.CrossfeedEnable;
        ChkSideReverb.IsChecked = _config.ReverbEnable;
    }

    // ---- Language Switching (Instant Zero-Restart) ----
    private static string BuildFileFilter(string labelKey, string pattern, bool includeAll = true) =>
        includeAll
            ? $"{Loc.T(labelKey)}|{pattern}|{Loc.T("S_Filter_AllFiles")}|*.*"
            : $"{Loc.T(labelKey)}|{pattern}";

    private static string GetEqPresetResourceKey(string presetName) => presetName switch
    {
        "Acoustic" => "S_EqPreset_Acoustic",
        "Bass" => "S_EqPreset_Bass",
        "Beats" => "S_EqPreset_Beats",
        "Classic" => "S_EqPreset_Classic",
        "Clear" => "S_EqPreset_Clear",
        "Deep" => "S_EqPreset_Deep",
        "Dubstep" => "S_EqPreset_Dubstep",
        "Electronic" => "S_EqPreset_Electronic",
        "Flat" => "S_EqPreset_Flat",
        "Hardstyle" => "S_EqPreset_Hardstyle",
        "Hip-Hop" => "S_EqPreset_HipHop",
        "Jazz" => "S_EqPreset_Jazz",
        "Metal" => "S_EqPreset_Metal",
        "Movie" => "S_EqPreset_Movie",
        "Pop" => "S_EqPreset_Pop",
        "R&B" => "S_EqPreset_RnB",
        "Rock" => "S_EqPreset_Rock",
        "Vocal Booster" => "S_EqPreset_VocalBooster",
        _ => "S_EqPreset_Flat"
    };

    private static string GetEqPresetDisplayName(EqPresetDefinition preset) =>
        Loc.T(GetEqPresetResourceKey(preset.Name), preset.Name);

    private static string GetReverbPresetDisplayName(int index, string fallback) =>
        Loc.T($"S_ReverbPreset_{index}", fallback);

    private void OnQuickLangToggleClick(object sender, RoutedEventArgs e)
    {
        string target = Loc.IsEnglish ? "zh-CN" : "en-US";
        ApplyLanguagePreference(target, save: true);
    }

    private void OnLanguageComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        if (CmbLanguage.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            ApplyLanguagePreference(tag, save: true);
    }

    private void ApplyLanguagePreference(string setting, bool save)
    {
        string normalized = UiPreferencesManager.NormalizeLanguageSetting(setting);
        _uiPrefs.Language = normalized;

        string effective = UiPreferencesManager.ResolveEffectiveLanguage(normalized);
        Loc.ApplyLanguage(effective);
        RefreshLocalizedDynamicText();

        if (save)
        {
            try
            {
                UiPreferencesManager.Save(_uiPrefs);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TxtFooter.Text = Loc.F("S_Lang_SaveFailed", ex.Message);
                return;
            }
        }

        TxtFooter.Text = Loc.F("S_Footer_LangSwitched", effective == "en-US" ? "English" : "简体中文");
    }

    private static string FormatAutoEqResult(AutoEqParser.AutoEqConversionResult res) => res.Code switch
    {
        "empty" => Loc.T("S_AutoEq_Empty"),
        "graphic_eq" => Loc.F("S_AutoEq_ImportedGraphic", res.Arg0),
        "parametric_eq" => Loc.F("S_AutoEq_ConvertedPeq", res.Arg0, res.Arg1),
        "unrecognized" => Loc.T("S_AutoEq_Unrecognized"),
        _ => res.Summary
    };

    private static string FormatElevatedResult(ElevatedActionResult res) => res.Code switch
    {
        "ok" => Loc.T("S_Apo_Done"),
        "not_found" => Loc.F("S_Apo_NotFound", res.Detail),
        "start_failed" => Loc.T("S_Apo_StartFailed"),
        "timeout" => Loc.F("S_Apo_Timeout", res.Detail),
        "exit_code" => Loc.F("S_Apo_ExitCode", res.Detail),
        "cancelled" => Loc.T("S_Apo_Cancelled"),
        _ => res.Message
    };

    private static string FormatUpdateErrorByCode(string code, string detail, string fallback) => code switch
    {
        "auto_check_disabled" => Loc.T("S_Update_ErrAutoCheckDisabled"),
        "not_configured" => Loc.T("S_Settings_UpdateNotConfigured"),
        "cancelled" => Loc.T("S_Update_ErrCancelled"),
        "timeout" => Loc.T("S_Update_ErrTimeout"),
        "http_404" => Loc.T("S_Update_ErrHttp404"),
        "http_403" => Loc.T("S_Update_ErrHttp403"),
        "http_error" => Loc.F("S_Update_ErrHttp", detail),
        "manifest_not_found" => Loc.F("S_Update_ErrManifestNotFound", detail),
        "unsupported_feed_url" => Loc.F("S_Update_ErrUnsupportedFeed", detail),
        "manifest_empty" => Loc.T("S_Update_ErrManifestEmpty"),
        "manifest_not_object" => Loc.T("S_Update_ErrManifestNotObject"),
        "manifest_missing_version" => Loc.T("S_Update_ErrManifestMissingVersion"),
        "parse_error" => Loc.F("S_Update_ErrParse", detail),
        "no_download_url" => Loc.T("S_Update_ErrNoDownloadUrl"),
        "only_exe_allowed" => Loc.T("S_Update_ErrOnlyExe"),
        "installer_not_found" => Loc.F("S_Update_ErrInstallerNotFound", detail),
        "unsupported_download_url" => Loc.F("S_Update_ErrUnsupportedDownloadUrl", detail),
        "installer_empty" => Loc.T("S_Update_ErrInstallerEmpty"),
        "installer_bad_header" => Loc.T("S_Update_ErrInstallerBadHeader"),
        "installer_sha_mismatch" => FormatShaMismatch(detail),
        _ => string.IsNullOrWhiteSpace(detail) ? fallback : detail
    };

    private static string FormatShaMismatch(string detail)
    {
        var parts = detail.Split('|');
        string expected = parts.Length > 0 ? parts[0] : "";
        string actual = parts.Length > 1 ? parts[1] : "";
        return Loc.F("S_Update_ErrInstallerShaMismatch", expected, actual);
    }

    private void RefreshLocalizedDynamicText()
    {
        if (BtnQuickLang != null)
            BtnQuickLang.Content = Loc.IsEnglish ? "中文" : "EN";

        if (CmbLanguage != null)
        {
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                string target = UiPreferencesManager.NormalizeLanguageSetting(_uiPrefs.Language);
                for (int i = 0; i < CmbLanguage.Items.Count; i++)
                {
                    if (CmbLanguage.Items[i] is ComboBoxItem ci &&
                        string.Equals(ci.Tag?.ToString(), target, StringComparison.OrdinalIgnoreCase))
                    {
                        CmbLanguage.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally { _suppressUiEvents = prev; }
        }

        RebuildTrayMenu();
        UpdatePowerPillVisual();
        RefreshActiveChainOverview();
        UpdateTelemetryTexts();
        UpdateDeviceProfileCard();
        UpdateStereoLabel();

        // Quick preset placeholder & manage items (replace item instances so WPF ComboBox SelectionBoxItem updates)
        if (CmbQuickPreset != null && CmbQuickPreset.Items.Count > 0)
        {
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                int prevSel = CmbQuickPreset.SelectedIndex;
                CmbQuickPreset.Items[0] = new ComboBoxItem { Content = Loc.T("S_Top_QuickPresetPlaceholder") };
                int lastIdx = CmbQuickPreset.Items.Count - 1;
                if (lastIdx > 0 && CmbQuickPreset.Items[lastIdx] is ComboBoxItem lastItem &&
                    string.Equals(lastItem.Tag as string, "__manage__", StringComparison.Ordinal))
                {
                    CmbQuickPreset.Items[lastIdx] = new ComboBoxItem
                    {
                        Content = Loc.T("S_Top_QuickPresetManage"),
                        Tag = "__manage__"
                    };
                }
                CmbQuickPreset.SelectedIndex = Math.Clamp(prevSel, 0, CmbQuickPreset.Items.Count - 1);
            }
            finally { _suppressUiEvents = prev; }
        }

        // 18 EQ preset chips
        foreach (var (btn, preset, key) in _eqPresetButtons)
            btn.Content = Loc.T(key, preset.Name);

        // 19 Reverb preset items
        if (CmbReverbPreset != null)
        {
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                int sel = CmbReverbPreset.SelectedIndex;
                CmbReverbPreset.Items.Clear();
                foreach (var rp in DspConfigModel.OfficialReverbPresets)
                    CmbReverbPreset.Items.Add(new ComboBoxItem
                    {
                        Content = $"{rp.Index} - {GetReverbPresetDisplayName(rp.Index, rp.Name)}",
                        Tag = rp.Index
                    });
                if (sel >= 0 && sel < CmbReverbPreset.Items.Count)
                    CmbReverbPreset.SelectedIndex = sel;
            }
            finally { _suppressUiEvents = prev; }
        }

        // 17 Reverb parameter labels
        foreach (var kv in _reverbControls)
            kv.Value.NameLbl.Text = Loc.T(kv.Key);

        // PEQ / GEQ toggle buttons & dynamic lists
        if (BtnPeqToggleText != null)
            BtnPeqToggleText.Content = _peqTextMode ? Loc.T("S_Peq_BandList") : Loc.T("S_Peq_TextEdit");
        if (BtnGeqToggleMode != null)
            BtnGeqToggleMode.Content = _geqViewMode == 1 ? Loc.T("S_Geq_NodeList") : Loc.T("S_Geq_TextEdit");
        if (BtnToggleAutoEqSearch != null)
            BtnToggleAutoEqSearch.Content = _geqViewMode == 2 ? Loc.T("S_Geq_BackToNodes") : Loc.T("S_Geq_OnlineSearch");
        if (ListPeqBands != null) RebuildPeqBandList();
        if (ListGeqNodes != null) RebuildGeqNodeList();

        // Convolver info & waveform hint
        UpdateConvolverInfoText();
        if (TxtIrSrPath != null) UpdateIrRateTextBox();
        if (CanvasIrWave != null && _irWavePeaks.Length == 0) RedrawIrWaveform();

        // DDC count
        if (_ddcDb.Entries.Count > 0 && TxtDdcDbCount != null)
            TxtDdcDbCount.Text = Loc.F("S_Ddc_DbCount", _ddcFiltered.Count, _ddcDb.Entries.Count);

        // Liveprog metadata
        if (TxtEelMeta != null)
        {
            if (_currentEelDoc != null && !string.IsNullOrWhiteSpace(_currentEelDoc.Description))
            {
                string meta = _currentEelDoc.Description;
                if (_currentEelDoc.Tags.Count > 0)
                    meta = Loc.F("S_Live_TagsPrefix", meta, string.Join(", ", _currentEelDoc.Tags));
                TxtEelMeta.Text = meta;
            }
            else if (_bundledEelCount > 0)
            {
                TxtEelMeta.Text = Loc.F("S_Live_DefaultMeta", _bundledEelCount);
            }
            else
            {
                TxtEelMeta.Text = Loc.T("S_Live_DefaultMetaStatic");
            }
        }

        // Audio device badges (preserve selection)
        RenderAudioDeviceListItems();

        // Data dir & update texts
        if (TxtDataDir != null)
            TxtDataDir.Text = Loc.F("S_Settings_DataDir", JamesDspPaths.DataDirectory);
        if (TxtCurrentVersion != null)
            TxtCurrentVersion.Text = Loc.F("S_Settings_CurrentVersion", _appVersion);
        if (_availableUpdate != null && BannerUpdate != null && BannerUpdate.Visibility == Visibility.Visible)
            UpdateBannerTexts(_availableUpdate);
        else
            RefreshIdleUpdateStatusText();
    }

    private void RefreshActiveChainOverview()
    {
        SyncSidebarSwitches();

        var modules = new (string Label, string NavKey, bool Enabled)[]
        {
            (Loc.T("S_Chain_Comp"), "Comp", _config.CompanderEnable),
            (Loc.T("S_Chain_Bass"), "Bass", _config.BassEnable),
            (Loc.T("S_Chain_Eq"), "Eq", _config.ToneEnable),
            (Loc.T("S_Chain_Peq"), "Peq", _config.PeqEnable),
            (Loc.T("S_Chain_Geq"), "Geq", _config.GraphicEqEnable),
            (Loc.T("S_Chain_Ddc"), "Ddc", _config.DdcEnable),
            (Loc.T("S_Chain_Conv"), "Conv", _config.ConvolverEnable),
            (Loc.T("S_Chain_Live"), "Live", _config.LiveprogEnable),
            (Loc.T("S_Chain_Tube"), "Tube", _config.TubeEnable),
            (Loc.T("S_Chain_Stereo"), "Stereo", _config.StereoWideEnable),
            (Loc.T("S_Chain_Crossfeed"), "Crossfeed", _config.CrossfeedEnable),
            (Loc.T("S_Chain_Reverb"), "Reverb", _config.ReverbEnable)
        };

        int activeCount = modules.Count(m => m.Enabled);
        TxtStatusActiveCount.Text = Loc.F("S_Status_ActiveCount", activeCount);

        PanelActiveChain.Children.Clear();
        foreach (var m in modules)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 5.5, 10, 5.5),
                Margin = new Thickness(0, 0, 7, 7),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            pill.SetResourceReference(Border.BackgroundProperty, m.Enabled ? "M3CardHeaderActive" : "M3ChipBg");
            pill.SetResourceReference(Border.BorderBrushProperty, m.Enabled ? "M3Primary" : "M3Outline");

            var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            var dot = new Ellipse
            {
                Width = 6.5, Height = 6.5,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            dot.SetResourceReference(Shape.FillProperty, m.Enabled ? "M3Primary" : "M3SwitchThumbOff");
            var txt = new TextBlock
            {
                Text = m.Label,
                FontSize = 11.5,
                FontWeight = m.Enabled ? FontWeights.SemiBold : FontWeights.Normal
            };
            txt.SetResourceReference(TextBlock.ForegroundProperty, m.Enabled ? "M3TextPrimary" : "M3TextSecondary");

            sp.Children.Add(dot);
            sp.Children.Add(txt);
            pill.Child = sp;

            string navKey = m.NavKey;
            pill.MouseLeftButtonUp += (_, _) => SelectNav(navKey);
            PanelActiveChain.Children.Add(pill);
        }
    }

    private void SetupTrayIcon()
    {
        try
        {
            System.Drawing.Icon? icon = null;
            if (!string.IsNullOrEmpty(Environment.ProcessPath))
            {
                try { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { }
            }
            if (icon == null)
            {
                using var bmp = new Bitmap(32, 32);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(System.Drawing.Color.FromArgb(28, 27, 31));
                    using var br = new SolidBrush(System.Drawing.Color.FromArgb(103, 80, 164));
                    g.FillEllipse(br, 2, 2, 28, 28);
                    using var font = new Font("Segoe UI", 13, System.Drawing.FontStyle.Bold);
                    using var fg = new SolidBrush(System.Drawing.Color.White);
                    g.DrawString("J", font, fg, 9, 4);
                }
                icon = System.Drawing.Icon.FromHandle(bmp.GetHicon());
            }
            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Text = $"JamesDSP for Windows v{_appVersion}",
                Visible = true
            };
            RebuildTrayMenu();
            _trayIcon.DoubleClick += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
        }
        catch { }
    }

    private void RebuildTrayMenu()
    {
        if (_trayIcon == null) return;
        var oldMenu = _trayIcon.ContextMenuStrip;
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(Loc.T("S_Tray_Open"), null, (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); });
        menu.Items.Add(Loc.T("S_Tray_TogglePower"), null, (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                _config.MasterEnable = !_config.MasterEnable;
                UpdatePowerPillVisual();
                SchedulePublish();
            });
        });
        menu.Items.Add(Loc.T("S_Tray_Feedback"), null, (_, _) =>
        {
            Dispatcher.Invoke(() => OpenGitHubFeedback(FeedbackKind.General));
        });
        menu.Items.Add("-");
        menu.Items.Add(Loc.T("S_Tray_Exit"), null, (_, _) => { _reallyExit = true; Close(); });
        _trayIcon.ContextMenuStrip = menu;
        oldMenu?.Dispose();
    }

    private void BuildDynamicControls()
    {
        // 15-band EQ readout, frequency labels, and flexible frequency editors
        for (int i = 0; i < 15; i++)
        {
            var rLbl = new TextBlock
            {
                Text = "0.0",
                FontSize = 9.5,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            rLbl.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            GridEqReadout.Children.Add(rLbl);
            _eqReadouts[i] = rLbl;

            var fLbl = new TextBlock
            {
                Text = FormatShortFreq(_eqFreqs[i]),
                FontSize = 9.5,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            fLbl.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            GridEqFreqs.Children.Add(fLbl);

            int idx = i;
            var tb = new TextBox
            {
                Text = _eqFreqs[i].ToString("0", CultureInfo.InvariantCulture),
                FontSize = 9.5,
                Padding = new Thickness(2, 3, 2, 3),
                Margin = new Thickness(1, 0, 1, 0),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center
            };
            tb.LostFocus += (_, _) => ApplyFlexFreqInput(idx);
            tb.KeyDown += (_, ke) => { if (ke.Key == Key.Enter) ApplyFlexFreqInput(idx); };
            GridEqFlexFreqs.Children.Add(tb);
            _eqFlexInputs[i] = tb;
        }

        // All 18 Official Android EQ Presets
        _eqPresetButtons.Clear();
        PanelEqPresetChips.Children.Clear();
        foreach (var preset in DspConfigModel.OfficialEqPresets)
        {
            string resKey = GetEqPresetResourceKey(preset.Name);
            var btn = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("M3Chip"),
                Content = Loc.T(resKey, preset.Name),
                Padding = new Thickness(9, 4.5, 9, 4.5),
                FontSize = 11.5
            };
            var captured = preset;
            btn.Click += (_, _) =>
            {
                if (!_isUiReady) return;
                Array.Copy(captured.Gains15, _eqGains, 15);
                UpdateEqReadouts();
                _config.SetToneEq(_eqFreqs, _eqGains);
                SyncActiveEqPresetChip();
                RedrawEqCurve();
                SchedulePublish();
                TxtFooter.Text = Loc.F("S_Footer_EqPreset", GetEqPresetDisplayName(captured));
            };
            PanelEqPresetChips.Children.Add(btn);
            _eqPresetButtons.Add((btn, preset, resKey));
        }

        // 7-band Compander readout & frequency labels
        string[] compNames = ["95", "200", "400", "800", "1.6k", "3.4k", "7.5k"];
        for (int i = 0; i < 7; i++)
        {
            var rLbl = new TextBlock
            {
                Text = "0.00",
                FontSize = 10.5,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            rLbl.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            GridCompReadout.Children.Add(rLbl);
            _compReadouts[i] = rLbl;

            var fLbl = new TextBlock
            {
                Text = compNames[i],
                FontSize = 10.5,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            fLbl.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            GridCompFreqs.Children.Add(fLbl);
        }

        // All 19 Official Reverb Presets dropdown
        CmbReverbPreset.Items.Clear();
        foreach (var rp in DspConfigModel.OfficialReverbPresets)
            CmbReverbPreset.Items.Add(new ComboBoxItem { Content = $"{rp.Index} - {GetReverbPresetDisplayName(rp.Index, rp.Name)}", Tag = rp.Index });

        // Reverb 17 advanced parameters (exact libjamesdsp/reverb.c ranges)
        AddReverbParam("S_ReverbParam_Decay", 0.1, 30.0, () => _config.ReverbDecay, v => _config.ReverbDecay = v);
        AddReverbParam("S_ReverbParam_Delay", 0, 100, () => _config.ReverbDelay, v => _config.ReverbDelay = v);
        AddReverbParam("S_ReverbParam_Wet", -70, 10, () => _config.ReverbWet, v => _config.ReverbWet = v);
        AddReverbParam("S_ReverbParam_FinalDry", -40, 10, () => _config.ReverbFinalDry, v => _config.ReverbFinalDry = v);
        AddReverbParam("S_ReverbParam_FinalWet", -40, 10, () => _config.ReverbFinalWet, v => _config.ReverbFinalWet = v);
        AddReverbParam("S_ReverbParam_Width", 0, 1.5, () => _config.ReverbWidth, v => _config.ReverbWidth = v);
        AddReverbParam("S_ReverbParam_ReflAmount", 0, 1.5, () => _config.ReverbReflectionAmount, v => _config.ReverbReflectionAmount = v);
        AddReverbParam("S_ReverbParam_ReflFactor", 0.1, 3.0, () => _config.ReverbReflectionFactor, v => _config.ReverbReflectionFactor = v);
        AddReverbParam("S_ReverbParam_ReflWidth", -1.0, 1.0, () => _config.ReverbReflectionWidth, v => _config.ReverbReflectionWidth = v);
        AddReverbParam("S_ReverbParam_BassBoost", 0, 1.0, () => _config.ReverbBassBoost, v => _config.ReverbBassBoost = v);
        AddReverbParam("S_ReverbParam_LfoSpin", 0, 5.0, () => _config.ReverbLfoSpin, v => _config.ReverbLfoSpin = v);
        AddReverbParam("S_ReverbParam_LfoWander", 0, 1.0, () => _config.ReverbLfoWander, v => _config.ReverbLfoWander = v);
        AddReverbParam("S_ReverbParam_LpfInput", 1000, 22000, () => _config.ReverbLpfInput, v => _config.ReverbLpfInput = (int)v);
        AddReverbParam("S_ReverbParam_LpfBass", 100, 2000, () => _config.ReverbLpfBass, v => _config.ReverbLpfBass = (int)v);
        AddReverbParam("S_ReverbParam_LpfDamp", 1000, 22000, () => _config.ReverbLpfDamp, v => _config.ReverbLpfDamp = (int)v);
        AddReverbParam("S_ReverbParam_LpfOutput", 1000, 22000, () => _config.ReverbLpfOutput, v => _config.ReverbLpfOutput = (int)v);
        AddReverbParam("S_ReverbParam_Osf", 1, 2, () => _config.ReverbOsf, v => _config.ReverbOsf = Math.Clamp((int)Math.Round(v), 1, 2));
    }

    private static string FormatShortFreq(double f) =>
        f >= 1000.0 ? $"{f / 1000.0:0.#}k" : $"{f:0}";

    private void AddReverbParam(string resourceKey, double min, double max, Func<float> getter, Action<float> setter)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 14, 10) };
        var top = new DockPanel();
        var val = new TextBlock { Text = getter().ToString("0.##", CultureInfo.InvariantCulture), FontSize = 11.5 };
        DockPanel.SetDock(val, Dock.Right);
        top.Children.Add(val);
        var lTxt = new TextBlock { Text = Loc.T(resourceKey), FontSize = 12 };
        lTxt.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
        top.Children.Add(lTxt);
        var sld = new Slider
        {
            Style = (Style)FindResource("M3Slider"),
            Minimum = min, Maximum = max, Value = Math.Clamp(getter(), min, max)
        };
        sld.ValueChanged += (_, _) =>
        {
            if (!_isUiReady || _suppressUiEvents) return;
            setter((float)sld.Value);
            val.Text = getter().ToString("0.##", CultureInfo.InvariantCulture);
            SyncReverbPresetDropdown();
            SchedulePublish();
        };
        sp.Children.Add(top);
        sp.Children.Add(sld);
        GridReverbParams.Children.Add(sp);
        _reverbControls[resourceKey] = (sld, val, lTxt, getter, setter);
    }

    // ---- Complete Android Material You Theme Engine (8 Palettes + Dark/Light + AMOLED) ----
    private void OnThemeChipClick(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || sender is not System.Windows.Controls.Button btn) return;
        _currentTheme = btn.Tag?.ToString() ?? "lavender";
        ApplyTheme(_currentTheme, _isLightMode, _isPureBlack);
        TxtFooter.Text = Loc.F("S_Footer_ThemeSwitched", btn.Content?.ToString() ?? _currentTheme);
    }

    private void OnAppearanceModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        _isLightMode = ChkLightMode.IsChecked == true;
        _isPureBlack = ChkPureBlack.IsChecked == true;
        if (_isLightMode && _isPureBlack)
        {
            _isPureBlack = false;
            ChkPureBlack.IsChecked = false;
        }
        ApplyTheme(_currentTheme, _isLightMode, _isPureBlack);
    }

    private void ApplyTheme(string theme, bool lightMode, bool pureBlack)
    {
        static Color C(string hex) => (Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        void Set(string key, string hex) => System.Windows.Application.Current.Resources[key] = new SolidColorBrush(C(hex));

        // Base surface palette (Dark / AMOLED / Light)
        string bg, surf, elev, bar, txtP, txtS, outline, swOff, swThumb, chip, chipH, canvasBg, inputBg;
        if (lightMode)
        {
            bg = "#F7F5FA"; surf = "#FFFFFF"; elev = "#EFEBF5"; bar = "#F0ECF6";
            txtP = "#1C1B1F"; txtS = "#575261"; outline = "#C9C3D1";
            swOff = "#E2DCEB"; swThumb = "#7A7484"; chip = "#ECE7F3"; chipH = "#DFD8EA";
            canvasBg = "#EFEBF4"; inputBg = "#FFFFFF";
        }
        else if (pureBlack)
        {
            bg = "#000000"; surf = "#0E0D11"; elev = "#17151C"; bar = "#050507";
            txtP = "#E6E1E5"; txtS = "#BEB8C5"; outline = "#393442";
            swOff = "#26232B"; swThumb = "#8E8996"; chip = "#1C1921"; chipH = "#2A2633";
            canvasBg = "#09080B"; inputBg = "#0B0A0E";
        }
        else
        {
            bg = "#1C1B1F"; surf = "#25232A"; elev = "#2D2B33"; bar = "#211F26";
            txtP = "#E6E1E5"; txtS = "#CAC4D0"; outline = "#49454F";
            swOff = "#36343B"; swThumb = "#938F99"; chip = "#33303B"; chipH = "#413D4B";
            canvasBg = "#18171C"; inputBg = "#17161B";
        }

        // Accent palette from Android RootlessJamesDSP colors_*.xml
        string primary, onPrimary, hdrActive, fabBg, fabFg = "#FFFFFF";
        switch (theme)
        {
            case "greenapple":
                primary = lightMode ? "#006D2F" : "#7ADB8F";
                onPrimary = lightMode ? "#FFFFFF" : "#003915";
                hdrActive = lightMode ? "#C9F4D3" : "#1D4A28";
                fabBg = "#1E7A3E";
                break;
            case "honey":
                primary = lightMode ? "#885200" : "#FFB869";
                onPrimary = lightMode ? "#FFFFFF" : "#482900";
                hdrActive = lightMode ? "#FFE1C2" : "#563817";
                fabBg = "#B26B00";
                break;
            case "strawberry":
                primary = lightMode ? "#B61E40" : "#FFB2B9";
                onPrimary = lightMode ? "#FFFFFF" : "#67001B";
                hdrActive = lightMode ? "#FFD9DE" : "#632635";
                fabBg = "#B6324E";
                break;
            case "tealturquoise":
                primary = lightMode ? "#008080" : "#40E0D0";
                onPrimary = lightMode ? "#FFFFFF" : "#003737";
                hdrActive = lightMode ? "#C5ECEB" : "#134D4D";
                fabBg = "#008080";
                break;
            case "tidalwave":
                primary = lightMode ? "#006780" : "#5ED4FC";
                onPrimary = lightMode ? "#FFFFFF" : "#003544";
                hdrActive = lightMode ? "#C3EAF5" : "#004D61";
                fabBg = "#007BA0";
                break;
            case "yinyang":
                primary = lightMode ? "#111111" : "#E8E8E8";
                onPrimary = lightMode ? "#FFFFFF" : "#141414";
                hdrActive = lightMode ? "#DCDCDC" : "#3E3E42";
                fabBg = lightMode ? "#111111" : "#55555A";
                break;
            case "yotsuba":
                primary = lightMode ? "#AE3200" : "#FFB59E";
                onPrimary = lightMode ? "#FFFFFF" : "#5F1600";
                hdrActive = lightMode ? "#FFDAD0" : "#612A18";
                fabBg = "#AE3200";
                break;
            default: // lavender (Default M3)
                primary = lightMode ? "#6750A4" : "#D0BCFF";
                onPrimary = lightMode ? "#FFFFFF" : "#381E72";
                hdrActive = lightMode ? "#EADDFF" : "#4A4458";
                fabBg = "#6750A4";
                break;
        }

        Set("M3Bg", bg); Set("M3Surface", surf); Set("M3SurfaceElevated", elev);
        Set("M3BottomBar", bar); Set("M3CardHeaderActive", hdrActive);
        Set("M3Primary", primary); Set("M3OnPrimary", onPrimary);
        Set("M3FabBg", fabBg); Set("M3FabFg", fabFg);
        Set("M3TextPrimary", txtP); Set("M3TextSecondary", txtS);
        Set("M3Outline", outline); Set("M3SwitchTrackOff", swOff); Set("M3SwitchThumbOff", swThumb);
        Set("M3ChipBg", chip); Set("M3ChipHover", chipH);
        Set("M3CanvasBg", canvasBg); Set("M3InputBg", inputBg);
        System.Windows.Application.Current.Resources["M3PrimaryColor"] = C(primary);

        ApplyTitlebarTheme(bg, txtP, !lightMode);
        UpdatePowerPillVisual();
        RefreshActiveChainOverview();
        SyncActiveEqPresetChip();
        RedrawEqCurve();
        RedrawCompCurve();
        RedrawGraphicEqCurve();
        RedrawPeqCurve();
        RedrawIrWaveform();
    }

    private void SetHeaderActiveTint(Border header, bool active) =>
        header.SetResourceReference(Border.BackgroundProperty, active ? "M3CardHeaderActive" : "M3Surface");

    private void UpdateAllCardVisualStates()
    {
        SetHeaderActiveTint(HdrBass, _config.BassEnable);
        SetHeaderActiveTint(HdrTube, _config.TubeEnable);
        SetHeaderActiveTint(HdrStereo, _config.StereoWideEnable);
        SetHeaderActiveTint(HdrCrossfeed, _config.CrossfeedEnable);
        SyncSidebarSwitches();
    }

    private void UpdatePowerPillVisual()
    {
        if (BtnPowerPill == null || TxtPowerLabel == null) return;
        BtnPowerPill.Opacity = _config.MasterEnable ? 1.0 : 0.55;
        TxtPowerLabel.Text = _config.MasterEnable ? Loc.T("S_Top_PowerOn") : Loc.T("S_Top_PowerOff");
    }

    private void OnMasterFabClick(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        _config.MasterEnable = !_config.MasterEnable;
        UpdatePowerPillVisual();
        SchedulePublish();
        TxtFooter.Text = _config.MasterEnable ? Loc.T("S_Footer_MasterOn") : Loc.T("S_Footer_MasterOff");
    }

    private void OnResetAllClick(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        var res = MessageBox.Show(Loc.T("S_Dialog_ResetAllMsg"), Loc.T("S_Dialog_ResetAllTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        _config = DspConfigModel.CreateDefaults();
        PersistActivePresetName("");
        SyncControlsFromConfig();
        SyncActivePresetSelection();
        UpdateAllCardVisualStates();
        UpdatePowerPillVisual();
        RefreshActiveChainOverview();
        RedrawEqCurve();
        RedrawCompCurve();
        RedrawGraphicEqCurve();
        RedrawPeqCurve();
        _ipc.PublishConfig(_config, forceLiveprogReload: true);
        TxtFooter.Text = Loc.T("S_Footer_ResetAllDone");
    }

    private void LoadBundledAssets()
    {
        string assetsDir = FindAssetsDirectory();
        if (string.IsNullOrEmpty(assetsDir)) return;

        string irDir = System.IO.Path.Combine(assetsDir, "irs");
        if (Directory.Exists(irDir))
        {
            LstBundledIr.Items.Clear();
            foreach (var f in Directory.EnumerateFiles(irDir).OrderBy(x => x))
                LstBundledIr.Items.Add(new ListBoxItem { Content = System.IO.Path.GetFileName(f), Tag = f });
        }

        string vdcDir = System.IO.Path.Combine(assetsDir, "vdc");
        if (Directory.Exists(vdcDir))
        {
            PanelBundledVdcChips.Children.Clear();
            foreach (var f in Directory.EnumerateFiles(vdcDir, "*.vdc").OrderBy(x => x))
            {
                string full = f;
                var chip = new System.Windows.Controls.Button
                {
                    Style = (Style)FindResource("M3Chip"),
                    Content = System.IO.Path.GetFileNameWithoutExtension(f),
                    Padding = new Thickness(9, 4, 9, 4),
                    FontSize = 11.5
                };
                chip.Click += (_, _) =>
                {
                    if (!TryStageAssetForUi(full, "vdc", out var staged))
                        return;
                    TxtDdcPath.Text = staged;
                    _config.DdcFile = staged;
                    SchedulePublish();
                    TxtFooter.Text = Loc.F("S_Footer_DdcSelected", System.IO.Path.GetFileName(staged));
                };
                PanelBundledVdcChips.Children.Add(chip);
            }
        }

        string eelDir = System.IO.Path.Combine(assetsDir, "liveprog");
        if (Directory.Exists(eelDir))
        {
            CmbBundledEel.Items.Clear();
            int count = 0;
            foreach (var f in Directory.EnumerateFiles(eelDir, "*.eel").OrderBy(x => x))
            {
                CmbBundledEel.Items.Add(new ComboBoxItem { Content = System.IO.Path.GetFileName(f), Tag = f });
                count++;
            }
            _bundledEelCount = count;
            TxtEelMeta.Text = Loc.F("S_Live_DefaultMeta", count);
        }

        string ddcJson = System.IO.Path.Combine(assetsDir, "DDCData.json");
        if (File.Exists(ddcJson))
        {
            try
            {
                _ddcDb = DdcDatabase.LoadFromFile(ddcJson);
                FilterDdcList("");
            }
            catch (Exception ex)
            {
                TxtDdcDbCount.Text = Loc.F("S_Ddc_DbFailed", ex.Message);
            }
        }
    }

    private static string FindAssetsDirectory()
    {
        string programDataAssets = System.IO.Path.Combine(JamesDspPaths.DataDirectory, "assets");
        if (Directory.Exists(programDataAssets) &&
            File.Exists(System.IO.Path.Combine(programDataAssets, "DDCData.json")))
        {
            return System.IO.Path.GetFullPath(programDataAssets);
        }

        string[] candidates =
        [
            System.IO.Path.Combine(AppContext.BaseDirectory, "assets"),
            System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets")
        ];
        foreach (var c in candidates)
            if (Directory.Exists(c)) return System.IO.Path.GetFullPath(c);
        return "";
    }

    private void SyncControlsFromConfig()
    {
        _suppressUiEvents = true;
        try
        {
            SldLimThresh.Value = Math.Clamp(_config.MasterLimThreshold, -60, -0.1);
            LblLimThresh.Text = $"{SldLimThresh.Value:0.00} dB";
            SldLimRel.Value = Math.Clamp(_config.MasterLimRelease, 1.5, 500);
            LblLimRel.Text = $"{SldLimRel.Value:0.00} ms";
            SldPostGain.Value = Math.Clamp(_config.MasterPostGain, -15, 15);
            LblPostGain.Text = $"{_config.MasterPostGain:0.00} dB";

            ChkCompander.IsChecked = _config.CompanderEnable;
            CmbCompGran.SelectedIndex = Math.Clamp(_config.CompanderGranularity, 0, 4);
            CmbCompTf.SelectedIndex = Math.Clamp(_config.CompanderTimeFreqTransforms, 0, 3);
            SldCompTc.Value = Math.Clamp(_config.CompanderTimeConstant, 0.06, 0.30);
            LblCompTc.Text = $"{SldCompTc.Value:0.00} s";
            Array.Copy(_config.GetCompanderGains(), _compGains, 7);
            UpdateCompReadouts();

            ChkBass.IsChecked = _config.BassEnable;
            SldBassGain.Value = Math.Clamp(_config.BassMaxGain, 0, 15);
            LblBassGain.Text = $"{_config.BassMaxGain:0.0} dB";

            ChkEq.IsChecked = _config.ToneEnable;
            CmbEqFilter.SelectedIndex = Math.Clamp(_config.ToneFilterType, 0, 5);
            CmbEqInterp.SelectedIndex = Math.Clamp(_config.ToneInterpolation, 0, 1);
            Array.Copy(_config.GetToneEqFreqs(), _eqFreqs, 15);
            Array.Copy(_config.GetToneEqGains(), _eqGains, 15);
            UpdateEqFreqLabels();
            UpdateEqReadouts();
            SyncActiveEqPresetChip();

            ChkPeq.IsChecked = _config.PeqEnable;
            SldPeqPreamp.Value = Math.Clamp(_config.PeqPreamp, -30, 0);
            LblPeqPreamp.Text = $"{SldPeqPreamp.Value:0.0} dB";
            _peqBands.Deserialize(_config.PeqBands);
            RebuildPeqBandList();

            ChkGraphicEq.IsChecked = _config.GraphicEqEnable;
            TxtGraphicEq.Text = _config.GraphicEqParam;
            RebuildGeqNodeList();

            ChkDdc.IsChecked = _config.DdcEnable;
            TxtDdcPath.Text = _config.DdcFile;

            ChkConvolver.IsChecked = _config.ConvolverEnable;
            TxtIrPath.Text = _config.ConvolverFile;
            CmbIrOpt.SelectedIndex = Math.Clamp(_config.ConvolverOptimizationMode, 0, 2);
            TxtIrWaveEdit.Text = _config.ConvolverWaveformEdit;
            SyncIrWaveSlidersFromConfig();
            if (CmbIrSampleRate.SelectedIndex < 0) CmbIrSampleRate.SelectedIndex = 1; // 48kHz
            UpdateIrRateTextBox();
            AutoSelectBundledIr(_config.ConvolverFile);

            ChkLiveprog.IsChecked = _config.LiveprogEnable;
            _currentEelFile = _config.LiveprogFile;
            AutoSelectBundledEel(_currentEelFile);
            if (!string.IsNullOrEmpty(_currentEelFile) && File.Exists(_currentEelFile))
            {
                string code = File.ReadAllText(_currentEelFile, Encoding.UTF8);
                TxtEelCode.Text = code;
                ParseAndRenderEelProperties(code, _currentEelFile);
            }

            ChkTube.IsChecked = _config.TubeEnable;
            double tubeDb = Math.Clamp(_config.TubePregain / 100.0, -3.0, 12.0);
            SldTubeDrive.Value = tubeDb;
            LblTubeDrive.Text = $"{tubeDb:0.00} dB";

            ChkStereoWide.IsChecked = _config.StereoWideEnable;
            SldStereoLevel.Value = Math.Clamp(_config.StereoWideLevel, 0, 100);
            UpdateStereoLabel();

            ChkCrossfeed.IsChecked = _config.CrossfeedEnable;
            CmbCrossfeedMode.SelectedIndex = _config.CrossfeedMode == 99 ? 6 : Math.Clamp(_config.CrossfeedMode, 0, 5);
            SldBs2bFcut.Value = Math.Clamp(_config.CrossfeedBs2bFcut, 300, 2000);
            LblBs2bFcut.Text = $"{_config.CrossfeedBs2bFcut} Hz";
            SldBs2bFeed.Value = Math.Clamp(_config.CrossfeedBs2bFeed, 10, 150);
            LblBs2bFeed.Text = $"{_config.CrossfeedBs2bFeed / 10.0:0.0} dB";

            ChkReverb.IsChecked = _config.ReverbEnable;
            SyncReverbSlidersFromConfig();
            SyncReverbPresetDropdown();

            ChkAutoDeviceProfile.IsChecked = _deviceProfiles.Settings.AutoSwitchEnabled;
            SyncSidebarSwitches();
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SchedulePublish()
    {
        if (!_isUiReady || _saveDebounce == null) return;
        _saveDebounce.Start();
    }

    // ---- Telemetry, Meters & Device Profile Auto-Switching ----
    private void OnMeterTick(object? sender, EventArgs e)
    {
        var t = _ipc.ReadTelemetry();
        double wL = MeterInL.Parent is FrameworkElement p1 ? p1.ActualWidth : 100;
        double wR = MeterOutL.Parent is FrameworkElement p2 ? p2.ActualWidth : 100;
        MeterInL.Width = Math.Clamp(t.InputPeakL, 0f, 1f) * wL;
        MeterInR.Width = Math.Clamp(t.InputPeakR, 0f, 1f) * wL;
        MeterOutL.Width = Math.Clamp(t.OutputPeakL, 0f, 1f) * wR;
        MeterOutR.Width = Math.Clamp(t.OutputPeakR, 0f, 1f) * wR;

        if (++_dllCheckCounter >= 40)
        {
            _dllCheckCounter = 0;
            _cachedDllRegistered = AudioDeviceInspector.IsDllRegistered();
        }

        if (++_devicePollCounter >= 100) // ~5s check default playback endpoint change
        {
            _devicePollCounter = 0;
            PollDefaultDeviceProfile();
        }

        _lastTelemetry = t;
        UpdateTelemetryTexts();

        if (t.ConvolverFrames > 0 && ViewConvolver.Visibility == Visibility.Visible)
            TxtIrInfo.Text = Loc.F("S_Conv_StatusLoadedApo", t.ConvolverChannels, t.ConvolverFrames);
    }

    private void UpdateTelemetryTexts()
    {
        if (ApoStatusDot == null || TxtApoBadge == null || TxtStatusEngine == null || TxtOverviewEngine == null) return;
        var t = _lastTelemetry;
        if (t != null && t.IsApoLive)
        {
            ApoStatusDot.Fill = Res("M3OkGreen");
            TxtApoBadge.Text = Loc.F("S_Top_ApoLive", $"{t.SampleRate / 1000.0:0.#}", t.LastProcessUs);
            TxtStatusEngine.Text = Loc.F("S_Status_EngineLive", t.SampleRate, t.LastProcessUs);
            TxtOverviewEngine.Text = Loc.F("S_Overview_EngineLive", t.SampleRate, t.LastProcessUs);
        }
        else if (_cachedDllRegistered)
        {
            ApoStatusDot.Fill = Res("M3WarnAmber");
            TxtApoBadge.Text = Loc.T("S_Top_ApoReady");
            TxtStatusEngine.Text = Loc.T("S_Status_EngineReady");
            TxtOverviewEngine.Text = Loc.T("S_Overview_EngineReady");
        }
        else
        {
            ApoStatusDot.Fill = Res("M3SwitchThumbOff");
            TxtApoBadge.Text = Loc.T("S_Top_ApoUnregistered");
            TxtStatusEngine.Text = Loc.T("S_Status_EngineUnregistered");
            TxtOverviewEngine.Text = Loc.T("S_Overview_EngineUnregistered");
        }
    }

    private AudioEndpointInfo? GetDefaultDevice() =>
        _devices.FirstOrDefault(d => d.IsDefault) ?? _devices.FirstOrDefault();

    private void UpdateDeviceProfileCard()
    {
        if (TxtActiveDeviceProfile == null) return;
        var def = GetDefaultDevice();
        if (def == null)
        {
            TxtActiveDeviceProfile.Text = Loc.T("S_Overview_DeviceProfileNone");
            return;
        }
        bool has = _deviceProfiles.HasProfile(def.Guid);
        string status = has ? Loc.T("S_Overview_DeviceProfileBound") : Loc.T("S_Overview_DeviceProfileUnbound");
        TxtActiveDeviceProfile.Text = Loc.F("S_Overview_DeviceProfileStatus", def.Name, def.Description, status);
    }

    private void PollDefaultDeviceProfile()
    {
        if (!_deviceProfiles.Settings.AutoSwitchEnabled) return;
        try
        {
            _devices = AudioDeviceInspector.EnumerateRenderEndpoints();
            var def = GetDefaultDevice();
            if (def == null || string.Equals(def.Guid, _lastDefaultDeviceGuid, StringComparison.OrdinalIgnoreCase)) return;

            if (!string.IsNullOrEmpty(_lastDefaultDeviceGuid))
                _deviceProfiles.SaveProfile(_lastDefaultDeviceGuid, _config);

            _lastDefaultDeviceGuid = def.Guid;
            if (_deviceProfiles.TryLoadProfile(def.Guid, out var loaded))
            {
                _config = loaded;
                SyncControlsFromConfig();
                SyncActivePresetSelection();
                UpdateAllCardVisualStates();
                UpdatePowerPillVisual();
                RefreshActiveChainOverview();
                RedrawEqCurve(); RedrawCompCurve(); RedrawGraphicEqCurve(); RedrawPeqCurve();
                _ipc.PublishConfig(_config, forceLiveprogReload: true);
                TxtFooter.Text = Loc.F("S_Footer_DeviceProfileSwitched", def.Name);
            }
            UpdateDeviceProfileCard();
        }
        catch { }
    }

    private void OnAutoDeviceProfileToggle(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        _deviceProfiles.Settings.AutoSwitchEnabled = ChkAutoDeviceProfile.IsChecked == true;
        var def = GetDefaultDevice();
        if (def != null) _lastDefaultDeviceGuid = def.Guid;
        _deviceProfiles.SaveSettings();
        TxtFooter.Text = _deviceProfiles.Settings.AutoSwitchEnabled
            ? Loc.T("S_Footer_DeviceProfileAutoOn")
            : Loc.T("S_Footer_DeviceProfileAutoOff");
    }

    private void OnSaveDeviceProfileClick(object sender, RoutedEventArgs e)
    {
        var def = GetDefaultDevice();
        if (def == null) return;
        _deviceProfiles.SaveProfile(def.Guid, _config);
        _lastDefaultDeviceGuid = def.Guid;
        UpdateDeviceProfileCard();
        TxtFooter.Text = Loc.F("S_Footer_DeviceProfileSaved", def.Name);
    }

    private void OnDeleteDeviceProfileClick(object sender, RoutedEventArgs e)
    {
        var def = GetDefaultDevice();
        if (def == null) return;
        _deviceProfiles.DeleteProfile(def.Guid);
        UpdateDeviceProfileCard();
        TxtFooter.Text = Loc.F("S_Footer_DeviceProfileDeleted", def.Name);
    }

    // ---- Output Control ----
    private void OnMasterSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblPostGain == null || LblLimThresh == null || LblLimRel == null) return;
        _config.MasterLimThreshold = (float)SldLimThresh.Value;
        _config.MasterLimRelease = (float)SldLimRel.Value;
        _config.MasterPostGain = (float)SldPostGain.Value;
        LblLimThresh.Text = $"{_config.MasterLimThreshold:0.00} dB";
        LblLimRel.Text = $"{_config.MasterLimRelease:0.00} ms";
        LblPostGain.Text = $"{_config.MasterPostGain:0.00} dB";
        SchedulePublish();
    }

    private void OnResetOutputClick(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        _suppressUiEvents = true;
        try
        {
            _config.MasterLimThreshold = -0.1f;
            _config.MasterLimRelease = 60.0f;
            _config.MasterPostGain = 0.0f;
            SldLimThresh.Value = -0.1; SldLimRel.Value = 60.0; SldPostGain.Value = 0.0;
            LblLimThresh.Text = "-0.10 dB"; LblLimRel.Text = "60.00 ms"; LblPostGain.Text = "0.00 dB";
        }
        finally { _suppressUiEvents = false; }
        SchedulePublish();
        TxtFooter.Text = Loc.T("S_Footer_OutputReset");
    }

    // ---- Compander (-1.20 .. +1.20, granularity 0..4, tf 0..3, tc 0.06..0.30s) ----
    private void OnCompanderChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.CompanderEnable = ChkCompander.IsChecked == true;
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void OnCompanderOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents || CmbCompGran == null || CmbCompTf == null) return;
        _config.CompanderGranularity = Math.Clamp(CmbCompGran.SelectedIndex, 0, 4);
        _config.CompanderTimeFreqTransforms = Math.Clamp(CmbCompTf.SelectedIndex, 0, 3);
        SchedulePublish();
    }

    private void OnCompanderTcChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblCompTc == null) return;
        _config.CompanderTimeConstant = (float)SldCompTc.Value;
        LblCompTc.Text = $"{_config.CompanderTimeConstant:0.00} s";
        SchedulePublish();
    }

    private void OnCompResetClick(object sender, RoutedEventArgs e)
    {
        Array.Clear(_compGains);
        UpdateCompReadouts();
        _config.SetCompanderResponse(DspConfigModel.DefaultCompFreqs, _compGains);
        RedrawCompCurve();
        SchedulePublish();
    }

    private void UpdateCompReadouts()
    {
        for (int i = 0; i < 7; i++)
            _compReadouts[i].Text = _compGains[i].ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void OnCompCanvasResized(object sender, SizeChangedEventArgs e) { if (_isUiReady) RedrawCompCurve(); }

    private void OnCompMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isUiReady) return;
        var pt = e.GetPosition(CanvasCompCurve);
        _dragCompIndex = FindNearestNode(CanvasCompCurve.ActualWidth, pt.X, DspConfigModel.DefaultCompFreqs, 40.0, 20000.0);
        if (_dragCompIndex >= 0) { CanvasCompCurve.CaptureMouse(); UpdateCompFromPoint(pt); }
    }

    private void OnCompMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCompIndex >= 0 && e.LeftButton == MouseButtonState.Pressed)
            UpdateCompFromPoint(e.GetPosition(CanvasCompCurve));
    }

    private void OnCompMouseUp(object sender, MouseEventArgs e)
    {
        if (_dragCompIndex >= 0)
        {
            _dragCompIndex = -1;
            CanvasCompCurve.ReleaseMouseCapture();
            RedrawCompCurve();
            SchedulePublish();
        }
    }

    private void UpdateCompFromPoint(Point pt)
    {
        double h = Math.Max(1, CanvasCompCurve.ActualHeight);
        double val = 1.2 - (pt.Y / h) * 2.4;
        if (Math.Abs(val) < 0.03) val = 0.0;
        _compGains[_dragCompIndex] = Math.Round(Math.Clamp(val, -1.2, 1.2), 2);
        UpdateCompReadouts();
        _config.SetCompanderResponse(DspConfigModel.DefaultCompFreqs, _compGains);
        RedrawCompCurve();
    }

    private void RedrawCompCurve()
    {
        try
        {
            var freqs = CreateLogFreqs(160, 40.0, 20000.0);
            var resp = NativeUiBridge.ComputeCompanderResponse(DspConfigModel.DefaultCompFreqs, _compGains, freqs);
            DrawShadedCurve(CanvasCompCurve, freqs, resp, -1.2, 1.2, DspConfigModel.DefaultCompFreqs, _compGains, _dragCompIndex, "+1.2", "0.0", "-1.2", 40.0, 20000.0);
        }
        catch { }
    }

    // ---- Bass Boost ----
    private void OnBassChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.BassEnable = ChkBass.IsChecked == true;
        SetHeaderActiveTint(HdrBass, _config.BassEnable);
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void OnBassSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblBassGain == null) return;
        _config.BassMaxGain = (float)SldBassGain.Value;
        LblBassGain.Text = $"{_config.BassMaxGain:0.0} dB";
        SchedulePublish();
    }

    // ---- Multimodal 15-Band EQ + Flexible Band Frequencies ----
    private void OnEqChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.ToneEnable = ChkEq.IsChecked == true;
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void OnEqOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents || CmbEqFilter == null || CmbEqInterp == null) return;
        _config.ToneFilterType = Math.Max(0, CmbEqFilter.SelectedIndex);
        _config.ToneInterpolation = Math.Max(0, CmbEqInterp.SelectedIndex);
        RedrawEqCurve();
        SchedulePublish();
    }

    private void OnEqFlexBandsToggle(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        bool flex = ChkEqFlexBands.IsChecked == true;
        GridEqFlexFreqs.Visibility = flex ? Visibility.Visible : Visibility.Collapsed;
        GridEqFreqs.Visibility = flex ? Visibility.Collapsed : Visibility.Visible;
        UpdateEqFreqLabels();
    }

    private void ApplyFlexFreqInput(int idx)
    {
        if (!_isUiReady || idx < 0 || idx >= 15) return;
        if (double.TryParse(_eqFlexInputs[idx].Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double f))
        {
            _eqFreqs[idx] = Math.Clamp(f, 20.0, 20000.0);
            _eqFlexInputs[idx].Text = _eqFreqs[idx].ToString("0", CultureInfo.InvariantCulture);
            UpdateEqFreqLabels();
            _config.SetToneEq(_eqFreqs, _eqGains);
            RedrawEqCurve();
            SchedulePublish();
        }
    }

    private void OnResetEqFreqsClick(object sender, RoutedEventArgs e)
    {
        Array.Copy(DspConfigModel.DefaultEqFreqs, _eqFreqs, 15);
        UpdateEqFreqLabels();
        _config.SetToneEq(_eqFreqs, _eqGains);
        RedrawEqCurve();
        SchedulePublish();
        TxtFooter.Text = Loc.T("S_Footer_EqFreqsReset");
    }

    private void OnResetEqFlatClick(object sender, RoutedEventArgs e)
    {
        Array.Clear(_eqGains);
        UpdateEqReadouts();
        _config.SetToneEq(_eqFreqs, _eqGains);
        SyncActiveEqPresetChip();
        RedrawEqCurve();
        SchedulePublish();
        TxtFooter.Text = Loc.T("S_Footer_EqFlatReset");
    }

    private void UpdateEqFreqLabels()
    {
        for (int i = 0; i < 15; i++)
        {
            if (GridEqFreqs.Children.Count > i && GridEqFreqs.Children[i] is TextBlock tb)
                tb.Text = FormatShortFreq(_eqFreqs[i]);
            if (_eqFlexInputs[i] != null)
                _eqFlexInputs[i].Text = _eqFreqs[i].ToString("0", CultureInfo.InvariantCulture);
        }
    }

    private void UpdateEqReadouts()
    {
        for (int i = 0; i < 15; i++)
            _eqReadouts[i].Text = _eqGains[i].ToString("0.0", CultureInfo.InvariantCulture);
    }

    private void OnEqCanvasResized(object sender, SizeChangedEventArgs e) { if (_isUiReady) RedrawEqCurve(); }

    private void OnEqMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isUiReady) return;
        var pt = e.GetPosition(CanvasEqCurve);
        _dragEqIndex = FindNearestNode(CanvasEqCurve.ActualWidth, pt.X, _eqFreqs, 20.0, 20000.0);
        if (_dragEqIndex >= 0) { CanvasEqCurve.CaptureMouse(); UpdateEqFromPoint(pt); }
    }

    private void OnEqMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragEqIndex >= 0 && e.LeftButton == MouseButtonState.Pressed)
            UpdateEqFromPoint(e.GetPosition(CanvasEqCurve));
    }

    private void OnEqMouseUp(object sender, MouseEventArgs e)
    {
        if (_dragEqIndex >= 0)
        {
            _dragEqIndex = -1;
            CanvasEqCurve.ReleaseMouseCapture();
            RedrawEqCurve();
            SchedulePublish();
        }
    }

    private void UpdateEqFromPoint(Point pt)
    {
        double h = Math.Max(1, CanvasEqCurve.ActualHeight);
        double gain = 18.0 - (pt.Y / h) * 36.0;
        _eqGains[_dragEqIndex] = Math.Round(Math.Clamp(gain, -15.0, 15.0), 1);
        UpdateEqReadouts();
        _config.SetToneEq(_eqFreqs, _eqGains);
        SyncActiveEqPresetChip();
        RedrawEqCurve();
    }

    private void RedrawEqCurve()
    {
        try
        {
            var resp = NativeUiBridge.ComputeEqResponse(
                _eqFreqs, _eqGains, _config.ToneFilterType, _config.ToneInterpolation, PlotFreqs);
            DrawShadedCurve(CanvasEqCurve, PlotFreqs, resp, -18, 18, _eqFreqs, _eqGains, _dragEqIndex, "+15 dB", "0 dB", "-15 dB", 20.0, 20000.0);
        }
        catch { }
    }

    private static int FindNearestNode(double canvasWidth, double x, double[] freqs, double minF, double maxF)
    {
        if (canvasWidth < 10) return -1;
        double logSpan = Math.Log10(maxF) - Math.Log10(minF);
        int best = 0;
        double bestDist = double.MaxValue;
        for (int i = 0; i < freqs.Length; i++)
        {
            double nx = canvasWidth * (Math.Log10(Math.Clamp(freqs[i], minF, maxF)) - Math.Log10(minF)) / logSpan;
            double d = Math.Abs(nx - x);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    // ---- Shared Shaded Spline Renderer ----
    private void DrawShadedCurve(
        Canvas canvas, double[] freqs, float[] dbVals, double minDb, double maxDb,
        double[]? nodeFreqs, double[]? nodeGains, int activeNodeIndex = -1,
        string topLabel = "+15 dB", string midLabel = "0 dB", string botLabel = "-15 dB",
        double minF = 20.0, double maxF = 20000.0)
    {
        canvas.Children.Clear();
        double w = canvas.ActualWidth;
        double h = canvas.ActualHeight;
        if (w < 20 || h < 20) return;

        var primaryColor = (Color)System.Windows.Application.Current.Resources["M3PrimaryColor"];
        var gridColor = _isLightMode ? Color.FromArgb(40, 60, 50, 80) : Color.FromArgb(45, 202, 196, 208);
        var zeroColor = _isLightMode ? Color.FromArgb(100, 60, 50, 80) : Color.FromArgb(115, 202, 196, 208);
        var axisBrush = new SolidColorBrush(_isLightMode ? Color.FromArgb(165, 60, 50, 80) : Color.FromArgb(150, 202, 196, 208));
        var gridBrush = new SolidColorBrush(gridColor);
        var zeroBrush = new SolidColorBrush(zeroColor);
        double logMin = Math.Log10(minF);
        double logSpan = Math.Max(1e-6, Math.Log10(maxF) - logMin);

        for (int i = 1; i < 6; i++)
        {
            double y = h * i / 6.0;
            canvas.Children.Add(new Line
            {
                X1 = 0, X2 = w, Y1 = y, Y2 = y,
                Stroke = (i == 3 ? zeroBrush : gridBrush),
                StrokeThickness = (i == 3 ? 1.15 : 0.8)
            });
        }

        void AddAxisLabel(string text, double y)
        {
            var tb = new TextBlock { Text = text, FontSize = 9.5, Foreground = axisBrush };
            Canvas.SetLeft(tb, 8); Canvas.SetTop(tb, y);
            canvas.Children.Add(tb);
        }
        AddAxisLabel(topLabel, 6);
        AddAxisLabel(midLabel, (h / 2.0) - 14);
        AddAxisLabel(botLabel, h - 18);

        double[] gridFs = nodeFreqs ?? [31.5, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
        foreach (var gf in gridFs)
        {
            double x = w * (Math.Log10(Math.Clamp(gf, minF, maxF)) - logMin) / logSpan;
            canvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = h, Stroke = gridBrush, StrokeThickness = 0.8 });
        }

        var areaGeo = new StreamGeometry();
        var strokePoly = new Polyline
        {
            Stroke = new SolidColorBrush(primaryColor),
            StrokeThickness = 2.6,
            StrokeLineJoin = PenLineJoin.Round
        };

        using (var ctx = areaGeo.Open())
        {
            for (int i = 0; i < freqs.Length; i++)
            {
                double x = w * (Math.Log10(Math.Clamp(freqs[i], minF, maxF)) - logMin) / logSpan;
                double clamped = Math.Clamp(double.IsFinite(dbVals[i]) ? dbVals[i] : 0.0, minDb, maxDb);
                double y = h * ((maxDb - clamped) / (maxDb - minDb));
                var pt = new Point(x, y);
                strokePoly.Points.Add(pt);
                if (i == 0) { ctx.BeginFigure(new Point(x, h), true, true); ctx.LineTo(pt, true, false); }
                else ctx.LineTo(pt, true, false);
            }
            ctx.LineTo(new Point(w, h), true, false);
        }
        areaGeo.Freeze();

        var fillGrad = new LinearGradientBrush(
            Color.FromArgb(118, primaryColor.R, primaryColor.G, primaryColor.B),
            Color.FromArgb(16, primaryColor.R, primaryColor.G, primaryColor.B),
            new Point(0, 0), new Point(0, 1));
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = areaGeo, Fill = fillGrad });
        canvas.Children.Add(strokePoly);

        if (nodeFreqs != null && nodeGains != null)
        {
            var dotBrush = new SolidColorBrush(primaryColor);
            var haloBrush = new SolidColorBrush(Color.FromArgb(80, primaryColor.R, primaryColor.G, primaryColor.B));
            for (int i = 0; i < nodeFreqs.Length; i++)
            {
                double x = w * (Math.Log10(Math.Clamp(nodeFreqs[i], minF, maxF)) - logMin) / logSpan;
                double y = h * ((maxDb - Math.Clamp(nodeGains[i], minDb, maxDb)) / (maxDb - minDb));
                if (i == activeNodeIndex)
                {
                    var halo = new Ellipse { Width = 20, Height = 20, Fill = haloBrush };
                    Canvas.SetLeft(halo, x - 10); Canvas.SetTop(halo, y - 10);
                    canvas.Children.Add(halo);
                }
                var dot = new Ellipse
                {
                    Width = i == activeNodeIndex ? 12 : 10,
                    Height = i == activeNodeIndex ? 12 : 10,
                    Fill = dotBrush, Stroke = Res("M3Bg"), StrokeThickness = 1.6
                };
                double half = dot.Width / 2.0;
                Canvas.SetLeft(dot, x - half); Canvas.SetTop(dot, y - half);
                canvas.Children.Add(dot);
            }
        }
    }

    // ---- PARAMETRIC EQ (NEW - FULL ANDROID PORT) ----
    private void OnPeqToggle(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.PeqEnable = ChkPeq.IsChecked == true;
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void OnPeqPreampChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblPeqPreamp == null) return;
        _config.PeqPreamp = (float)SldPeqPreamp.Value;
        LblPeqPreamp.Text = $"{_config.PeqPreamp:0.0} dB";
        RedrawPeqCurve();
        SchedulePublish();
    }

    private void RebuildPeqBandList()
    {
        ListPeqBands.Children.Clear();
        if (_peqBands.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = Loc.T("S_Peq_EmptyHint"),
                FontSize = 11.5, Margin = new Thickness(8, 12, 8, 12), TextWrapping = TextWrapping.Wrap
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            ListPeqBands.Children.Add(empty);
            return;
        }
        foreach (var b in _peqBands)
        {
            var captured = b;
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 6, 6),
                Margin = new Thickness(0, 0, 0, 4),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            card.SetResourceReference(Border.BackgroundProperty,
                _editingPeqId == b.Id ? "M3CardHeaderActive" : "M3ChipBg");

            var row = new DockPanel();
            var del = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("M3IconBtn"),
                Width = 26, Height = 26, FontSize = 12,
                Content = "🗑", ToolTip = Loc.T("S_Peq_DeleteTooltip")
            };
            del.SetResourceReference(Control.ForegroundProperty, "M3Primary");
            del.Click += (_, _) =>
            {
                _peqBands.RemoveAll(x => x.Id == captured.Id);
                if (_editingPeqId == captured.Id) { _editingPeqId = null; PanelPeqEditor.Visibility = Visibility.Collapsed; }
                CommitPeqBands();
            };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            var lbl = new TextBlock
            {
                Text = $"[{b.FilterType.ToDisplayLabel()}]  {b.Frequency:0.#} Hz  ·  {b.Gain:+0.0;-0.0;0.0} dB  ·  Q {b.Q:0.##}",
                FontSize = 12, VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(lbl);
            card.Child = row;
            card.MouseLeftButtonUp += (_, ev) =>
            {
                if (ev.OriginalSource is DependencyObject dep)
                {
                    DependencyObject? cur = dep;
                    while (cur != null && cur != card)
                    {
                        if (cur is System.Windows.Controls.Button) return;
                        cur = VisualTreeHelper.GetParent(cur);
                    }
                }
                _editingPeqId = captured.Id;
                CmbPeqType.SelectedIndex = (int)captured.FilterType;
                TxtPeqFreq.Text = captured.Frequency.ToString("0.##", CultureInfo.InvariantCulture);
                TxtPeqGain.Text = captured.Gain.ToString("0.##", CultureInfo.InvariantCulture);
                TxtPeqQ.Text = captured.Q.ToString("0.##", CultureInfo.InvariantCulture);
                PanelPeqEditor.Visibility = Visibility.Visible;
                RebuildPeqBandList();
            };
            ListPeqBands.Children.Add(card);
        }
    }

    private void CommitPeqBands()
    {
        _config.PeqBands = _peqBands.Serialize();
        RebuildPeqBandList();
        RedrawPeqCurve();
        SchedulePublish();
    }

    private void OnPeqAddBand(object sender, RoutedEventArgs e)
    {
        var nb = new ParametricEqBand(1000, 0, 1.41, ParametricEqFilterType.Peaking);
        _peqBands.Add(nb);
        _editingPeqId = nb.Id;
        CmbPeqType.SelectedIndex = 0;
        TxtPeqFreq.Text = "1000"; TxtPeqGain.Text = "0"; TxtPeqQ.Text = "1.41";
        PanelPeqEditor.Visibility = Visibility.Visible;
        CommitPeqBands();
    }

    private void OnPeqApplyEdit(object sender, RoutedEventArgs e)
    {
        if (_editingPeqId == null) return;
        var band = _peqBands.FirstOrDefault(x => x.Id == _editingPeqId.Value);
        if (band == null) return;
        var inv = CultureInfo.InvariantCulture;
        if (double.TryParse(TxtPeqFreq.Text.Trim(), NumberStyles.Float, inv, out double f) &&
            double.TryParse(TxtPeqGain.Text.Trim(), NumberStyles.Float, inv, out double g) &&
            double.TryParse(TxtPeqQ.Text.Trim(), NumberStyles.Float, inv, out double q))
        {
            band.Frequency = Math.Clamp(f, 20.0, 20000.0);
            band.Gain = Math.Clamp(g, -30.0, 30.0);
            band.Q = Math.Clamp(q, 0.1, 30.0);
            band.FilterType = ParametricEqFilterTypeExtensions.FromCode(CmbPeqType.SelectedIndex);
            _editingPeqId = null;
            PanelPeqEditor.Visibility = Visibility.Collapsed;
            CommitPeqBands();
            TxtPeqMsg.Text = Loc.T("S_Peq_BandUpdated");
        }
        else TxtPeqMsg.Text = Loc.T("S_Peq_InvalidNumber");
    }

    private void OnPeqCancelEdit(object sender, RoutedEventArgs e)
    {
        _editingPeqId = null;
        PanelPeqEditor.Visibility = Visibility.Collapsed;
        RebuildPeqBandList();
    }

    private void OnPeqReset(object sender, RoutedEventArgs e)
    {
        _peqBands.Clear();
        _editingPeqId = null;
        PanelPeqEditor.Visibility = Visibility.Collapsed;
        _config.PeqPreamp = 0f;
        _suppressUiEvents = true;
        SldPeqPreamp.Value = 0; LblPeqPreamp.Text = "0.0 dB";
        _suppressUiEvents = false;
        CommitPeqBands();
        TxtPeqMsg.Text = Loc.T("S_Peq_Cleared");
    }

    private void OnPeqToggleText(object sender, RoutedEventArgs e)
    {
        _peqTextMode = !_peqTextMode;
        PanelPeqListMode.Visibility = _peqTextMode ? Visibility.Collapsed : Visibility.Visible;
        PanelPeqTextMode.Visibility = _peqTextMode ? Visibility.Visible : Visibility.Collapsed;
        BtnPeqToggleText.Content = _peqTextMode ? Loc.T("S_Peq_BandList") : Loc.T("S_Peq_TextEdit");
        if (_peqTextMode) TxtPeqApoText.Text = _peqBands.ToApoString(_config.PeqPreamp);
    }

    private void OnPeqApplyText(object sender, RoutedEventArgs e)
    {
        var res = _peqBands.FromApoString(TxtPeqApoText.Text);
        _config.PeqPreamp = (float)Math.Clamp(res.PreampDb, -30.0, 0.0);
        _suppressUiEvents = true;
        SldPeqPreamp.Value = _config.PeqPreamp;
        LblPeqPreamp.Text = $"{_config.PeqPreamp:0.0} dB";
        _suppressUiEvents = false;
        CommitPeqBands();
        TxtPeqMsg.Text = Loc.F("S_Peq_TextParsed", _peqBands.Count, $"{res.PreampDb:0.0}", res.SkippedFilters);
    }

    private void OnPeqImportApo(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_ApoPeq", "*.txt;*.conf") };
        if (dlg.ShowDialog() == true)
        {
            var res = _peqBands.FromApoString(File.ReadAllText(dlg.FileName, Encoding.UTF8));
            _config.PeqPreamp = (float)Math.Clamp(res.PreampDb, -30.0, 0.0);
            _config.PeqEnable = true;
            _suppressUiEvents = true;
            ChkPeq.IsChecked = true;
            SldPeqPreamp.Value = _config.PeqPreamp;
            LblPeqPreamp.Text = $"{_config.PeqPreamp:0.0} dB";
            _suppressUiEvents = false;
            TxtPeqApoText.Text = _peqBands.ToApoString(_config.PeqPreamp);
            CommitPeqBands();
            RefreshActiveChainOverview();
            TxtPeqMsg.Text = Loc.F("S_Peq_Imported", _peqBands.Count, $"{res.PreampDb:0.0}");
        }
    }

    private void OnPeqExportApo(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = BuildFileFilter("S_Filter_ApoText", "*.txt", includeAll: false), DefaultExt = ".txt", FileName = "parametric_eq.txt" };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllText(dlg.FileName, _peqBands.ToApoString(_config.PeqPreamp), new UTF8Encoding(false));
            TxtPeqMsg.Text = Loc.F("S_Peq_Exported", dlg.FileName);
        }
    }

    private void OnPeqCanvasResized(object sender, SizeChangedEventArgs e) { if (_isUiReady) RedrawPeqCurve(); }

    private void RedrawPeqCurve()
    {
        var resp = ParametricEqMath.ComputeCombinedResponse(_peqBands, numPoints: 160);
        var vals = new float[PlotFreqs.Length];
        if (resp.Count == PlotFreqs.Length)
        {
            for (int i = 0; i < PlotFreqs.Length; i++)
                vals[i] = (float)(resp[i].GainDb + _config.PeqPreamp);
        }
        else
        {
            for (int i = 0; i < PlotFreqs.Length; i++) vals[i] = _config.PeqPreamp;
        }
        var nFreqs = _peqBands.Select(b => b.Frequency).ToArray();
        var nGains = _peqBands.Select(b => b.Gain + _config.PeqPreamp).ToArray();
        DrawShadedCurve(CanvasPeqCurve, PlotFreqs, vals, -20, 20, nFreqs, nGains, -1, "+20 dB", "0 dB", "-20 dB");
    }

    // ---- GraphicEQ / AutoEQ + Online AutoEQ Search ----
    private void OnGraphicEqToggle(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.GraphicEqEnable = ChkGraphicEq.IsChecked == true;
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void SetGeqPanelMode(int mode)
    {
        _geqViewMode = mode;
        PanelGeqNodes.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelGeqText.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
        PanelGeqAutoEq.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        BtnGeqToggleMode.Content = mode == 1 ? Loc.T("S_Geq_NodeList") : Loc.T("S_Geq_TextEdit");
        BtnToggleAutoEqSearch.Content = mode == 2 ? Loc.T("S_Geq_BackToNodes") : Loc.T("S_Geq_OnlineSearch");
        if (mode == 1) TxtGraphicEq.Text = _config.GraphicEqParam;
    }

    private void OnGeqToggleMode(object sender, RoutedEventArgs e) => SetGeqPanelMode(_geqViewMode == 1 ? 0 : 1);
    private void OnGeqToggleAutoEqMode(object sender, RoutedEventArgs e) => SetGeqPanelMode(_geqViewMode == 2 ? 0 : 2);

    private void RebuildGeqNodeList()
    {
        ListGeqNodes.Children.Clear();
        var pts = AutoEqParser.ParseGraphicEqPoints(_config.GraphicEqParam);
        for (int i = 0; i < pts.Count; i++)
        {
            int idx = i;
            var pt = pts[i];
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 3),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            card.SetResourceReference(Border.BackgroundProperty, _editingGeqIndex == idx ? "M3CardHeaderActive" : "M3ChipBg");

            var row = new DockPanel();
            var del = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("M3IconBtn"),
                Width = 26, Height = 26, FontSize = 12,
                Content = "🗑", ToolTip = Loc.T("S_Geq_DeleteNodeTooltip")
            };
            del.SetResourceReference(Control.ForegroundProperty, "M3Primary");
            var captured = pt;
            del.Click += (_, _) =>
            {
                var updated = AutoEqParser.ParseGraphicEqPoints(_config.GraphicEqParam);
                updated.RemoveAll(p => Math.Abs(p.FreqHz - captured.FreqHz) < 0.01);
                if (updated.Count < 2) return;
                _config.GraphicEqParam = AutoEqParser.FormatGraphicEq(updated);
                TxtGraphicEq.Text = _config.GraphicEqParam;
                _editingGeqIndex = -1; PanelGeqNodeEditor.Visibility = Visibility.Collapsed;
                RebuildGeqNodeList(); RedrawGraphicEqCurve(); SchedulePublish();
            };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);
            row.Children.Add(new TextBlock
            {
                Text = $"{pt.FreqHz:0.#} Hz    {pt.GainDb:+0.0;-0.0;0.0} dB",
                FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center
            });
            card.Child = row;
            card.MouseLeftButtonUp += (_, ev) =>
            {
                if (ev.OriginalSource is DependencyObject dep)
                {
                    DependencyObject? cur = dep;
                    while (cur != null && cur != card)
                    {
                        if (cur is System.Windows.Controls.Button) return;
                        cur = VisualTreeHelper.GetParent(cur);
                    }
                }
                _editingGeqIndex = idx;
                TxtGeqEditFreq.Text = pt.FreqHz.ToString("0.#", CultureInfo.InvariantCulture);
                TxtGeqEditGain.Text = pt.GainDb.ToString("0.##", CultureInfo.InvariantCulture);
                PanelGeqNodeEditor.Visibility = Visibility.Visible;
                RebuildGeqNodeList();
            };
            ListGeqNodes.Children.Add(card);
        }
    }

    private void OnGeqApplyNodeEdit(object sender, RoutedEventArgs e)
    {
        var pts = AutoEqParser.ParseGraphicEqPoints(_config.GraphicEqParam);
        if (_editingGeqIndex < 0 || _editingGeqIndex >= pts.Count) return;
        var inv = CultureInfo.InvariantCulture;
        if (double.TryParse(TxtGeqEditFreq.Text.Trim(), NumberStyles.Float, inv, out double f) &&
            double.TryParse(TxtGeqEditGain.Text.Trim(), NumberStyles.Float, inv, out double g))
        {
            pts[_editingGeqIndex] = new AutoEqParser.EqPoint(Math.Clamp(f, 10, 24000), Math.Clamp(g, -30, 30));
            _config.GraphicEqParam = AutoEqParser.FormatGraphicEq(pts);
            TxtGraphicEq.Text = _config.GraphicEqParam;
            _editingGeqIndex = -1;
            PanelGeqNodeEditor.Visibility = Visibility.Collapsed;
            RebuildGeqNodeList(); RedrawGraphicEqCurve(); SchedulePublish();
        }
    }

    private void OnGeqCancelNodeEdit(object sender, RoutedEventArgs e)
    {
        _editingGeqIndex = -1;
        PanelGeqNodeEditor.Visibility = Visibility.Collapsed;
        RebuildGeqNodeList();
    }

    private void OnGeqAddNode(object sender, RoutedEventArgs e)
    {
        SetGeqPanelMode(0);
        var pts = AutoEqParser.ParseGraphicEqPoints(_config.GraphicEqParam);
        double newFreq = pts.Any(p => Math.Abs(p.FreqHz - 500) < 1) ? 1200 : 500;
        pts.Add(new AutoEqParser.EqPoint(newFreq, 0));
        _config.GraphicEqParam = AutoEqParser.FormatGraphicEq(pts);
        TxtGraphicEq.Text = _config.GraphicEqParam;
        RebuildGeqNodeList(); RedrawGraphicEqCurve(); SchedulePublish();
    }

    private void OnGeqReset(object sender, RoutedEventArgs e)
    {
        _config.GraphicEqParam = "GraphicEQ: 25 0; 40 0; 63 0; 100 0; 160 0; 250 0; 400 0; 630 0; 1000 0; 1600 0; 2500 0; 4000 0; 6300 0; 10000 0; 16000 0";
        TxtGraphicEq.Text = _config.GraphicEqParam;
        _editingGeqIndex = -1; PanelGeqNodeEditor.Visibility = Visibility.Collapsed;
        RebuildGeqNodeList(); RedrawGraphicEqCurve(); SchedulePublish();
    }

    private void OnImportAutoEqFile(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_AutoEq", "*.txt;*.conf") };
        if (dlg.ShowDialog() == true)
        {
            string raw = File.ReadAllText(dlg.FileName, Encoding.UTF8);
            var conv = AutoEqParser.ConvertToGraphicEq(raw);
            string summary = FormatAutoEqResult(conv);
            if (conv.Ok)
            {
                _config.GraphicEqParam = conv.GraphicEqParam;
                TxtGraphicEq.Text = conv.GraphicEqParam;
                _config.GraphicEqEnable = true;
                ChkGraphicEq.IsChecked = true;
                RefreshActiveChainOverview();
                TxtGraphicEqMsg.Text = summary;
                RebuildGeqNodeList(); RedrawGraphicEqCurve(); SchedulePublish();
            }
            else TxtGraphicEqMsg.Text = summary;
        }
    }

    private void OnExportGraphicEqFile(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = BuildFileFilter("S_Filter_GraphicEqText", "*.txt", includeAll: false), DefaultExt = ".txt", FileName = "graphic_eq.txt" };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllText(dlg.FileName, _config.GraphicEqParam, new UTF8Encoding(false));
            TxtGraphicEqMsg.Text = Loc.F("S_Geq_Exported", dlg.FileName);
        }
    }

    private void OnApplyGraphicEqText(object sender, RoutedEventArgs e)
    {
        var conv = AutoEqParser.ConvertToGraphicEq(TxtGraphicEq.Text);
        string summary = FormatAutoEqResult(conv);
        if (conv.Ok)
        {
            _config.GraphicEqParam = conv.GraphicEqParam;
            TxtGraphicEq.Text = conv.GraphicEqParam;
            TxtGraphicEqMsg.Text = summary;
            RebuildGeqNodeList(); RedrawGraphicEqCurve(); SchedulePublish();
        }
        else TxtGraphicEqMsg.Text = summary;
    }

    private void OnAutoEqQueryKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnAutoEqSearchClick(sender, e);
    }

    private async void OnAutoEqSearchClick(object sender, RoutedEventArgs e)
    {
        string q = TxtAutoEqQuery.Text.Trim();
        if (string.IsNullOrEmpty(q)) return;
        BtnAutoEqSearch.IsEnabled = false;
        TxtAutoEqStatus.Text = Loc.T("S_Geq_Searching");
        try
        {
            var resp = await AutoEqApiClient.SearchAsync(q);
            _autoEqResults = resp.Results.ToList();
            LstAutoEqResults.ItemsSource = _autoEqResults.Select(r => r.ToString()).ToList();
            TxtAutoEqStatus.Text = _autoEqResults.Count == 0
                ? Loc.T("S_Geq_SearchEmpty")
                : Loc.F("S_Geq_SearchFound", _autoEqResults.Count, resp.IsPartial ? Loc.T("S_Geq_SearchPartial") : "");
        }
        catch (Exception ex)
        {
            TxtAutoEqStatus.Text = Loc.F("S_Geq_SearchFailed", ex.Message);
        }
        finally { BtnAutoEqSearch.IsEnabled = true; }
    }

    private async void OnAutoEqResultDoubleClick(object sender, MouseButtonEventArgs e) => await DownloadSelectedAutoEqAsync();
    private async void OnAutoEqApplySelectedClick(object sender, RoutedEventArgs e) => await DownloadSelectedAutoEqAsync();

    private async Task DownloadSelectedAutoEqAsync()
    {
        int idx = LstAutoEqResults.SelectedIndex;
        if (idx < 0 || idx >= _autoEqResults.Count) return;
        var item = _autoEqResults[idx];
        TxtAutoEqStatus.Text = Loc.F("S_Geq_Downloading", item.Name);
        try
        {
            string profile = await AutoEqApiClient.GetProfileAsync(item.Id);
            var conv = AutoEqParser.ConvertToGraphicEq(profile);
            string summary = FormatAutoEqResult(conv);
            if (conv.Ok)
            {
                _config.GraphicEqParam = conv.GraphicEqParam;
                TxtGraphicEq.Text = conv.GraphicEqParam;
                _config.GraphicEqEnable = true;
                ChkGraphicEq.IsChecked = true;
                RefreshActiveChainOverview();
                RebuildGeqNodeList(); RedrawGraphicEqCurve(); SchedulePublish();
                TxtGraphicEqMsg.Text = Loc.F("S_Geq_Applied", item.Name);
                TxtAutoEqStatus.Text = summary;
            }
            else TxtAutoEqStatus.Text = summary;
        }
        catch (Exception ex)
        {
            TxtAutoEqStatus.Text = Loc.F("S_Geq_DownloadFailed", ex.Message);
        }
    }

    private void OnGraphicEqCanvasResized(object sender, SizeChangedEventArgs e) { if (_isUiReady) RedrawGraphicEqCurve(); }

    private void RedrawGraphicEqCurve()
    {
        var pts = AutoEqParser.ParseGraphicEqPoints(_config.GraphicEqParam);
        var resp = new float[PlotFreqs.Length];
        if (pts.Count >= 2)
        {
            for (int i = 0; i < PlotFreqs.Length; i++)
            {
                double f = PlotFreqs[i];
                if (f <= pts[0].FreqHz) resp[i] = (float)pts[0].GainDb;
                else if (f >= pts[^1].FreqHz) resp[i] = (float)pts[^1].GainDb;
                else
                {
                    int hi = pts.FindIndex(p => p.FreqHz >= f);
                    var p0 = pts[hi - 1]; var p1 = pts[hi];
                    double t = (Math.Log10(f) - Math.Log10(p0.FreqHz)) / Math.Max(1e-9, Math.Log10(p1.FreqHz) - Math.Log10(p0.FreqHz));
                    resp[i] = (float)(p0.GainDb + (p1.GainDb - p0.GainDb) * t);
                }
            }
        }
        DrawShadedCurve(CanvasGraphicEq, PlotFreqs, resp, -18, 18, null, null, -1, "+15 dB", "0 dB", "-15 dB");
    }

    // ---- ViPER-DDC ----
    private void OnDdcChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.DdcEnable = ChkDdc.IsChecked == true;
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private bool TryStageAssetForUi(string rawPath, string category, out string stagedPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            stagedPath = "";
            return false;
        }
        if (AssetStaging.TryStageForApo(rawPath, category, out stagedPath, out var err))
            return true;

        TxtFooter.Text = Loc.F("S_Footer_AssetStageFailed", err ?? rawPath);
        return false;
    }

    private void OnBrowseVdc(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_Vdc", "*.vdc") };
        if (dlg.ShowDialog() == true)
        {
            if (!TryStageAssetForUi(dlg.FileName, "vdc", out var staged))
                return;
            TxtDdcPath.Text = staged;
            _config.DdcFile = staged;
            SchedulePublish();
        }
    }

    private void OnDdcSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        FilterDdcList(TxtDdcSearch.Text);
    }

    private void FilterDdcList(string query)
    {
        _ddcFiltered = string.IsNullOrWhiteSpace(query)
            ? _ddcDb.Entries.ToList()
            : _ddcDb.Entries.Where(x => x.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        LstDdcEntries.ItemsSource = _ddcFiltered.Select(x => x.DisplayName).ToList();
        TxtDdcDbCount.Text = Loc.F("S_Ddc_DbCount", _ddcFiltered.Count, _ddcDb.Entries.Count);
    }

    private void OnDdcEntryDoubleClick(object sender, MouseButtonEventArgs e) => ApplySelectedDdcEntry();
    private void OnApplyDdcEntry(object sender, RoutedEventArgs e) => ApplySelectedDdcEntry();

    private void ApplySelectedDdcEntry()
    {
        int idx = LstDdcEntries.SelectedIndex;
        if (idx < 0 || idx >= _ddcFiltered.Count) return;
        var entry = _ddcFiltered[idx];
        var vdcPath = _ddcDb.ExportEntryToVdc(entry, System.IO.Path.Combine(JamesDspPaths.DataDirectory, "vdc_generated"));
        TxtDdcPath.Text = vdcPath;
        _config.DdcFile = vdcPath;
        SchedulePublish();
        TxtFooter.Text = Loc.F("S_Footer_DdcApplied", entry.DisplayName);
    }

    // ---- Convolver (IR + Visual 6-Slider Editor + Waveform + Per-Sample-Rate IR) ----
    private void OnConvolverChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.ConvolverEnable = ChkConvolver.IsChecked == true;
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void SyncIrWaveSlidersFromConfig()
    {
        var v = _config.GetConvolverWaveEdit();
        SldIrCutStart.Value = Math.Clamp(v[0], -100, 0); LblIrCutStart.Text = $"{v[0]} dB";
        SldIrCutEnd.Value = Math.Clamp(v[1], -100, 0); LblIrCutEnd.Text = $"{v[1]} dB";
        SldIrShift1.Value = Math.Clamp(v[2], -512, 512); LblIrShift1.Text = $"{v[2]}";
        SldIrShift2.Value = Math.Clamp(v[3], -512, 512); LblIrShift2.Text = $"{v[3]}";
        SldIrShift3.Value = Math.Clamp(v[4], -512, 512); LblIrShift3.Text = $"{v[4]}";
        SldIrShift4.Value = Math.Clamp(v[5], -512, 512); LblIrShift4.Text = $"{v[5]}";
        TxtIrWaveEdit.Text = _config.ConvolverWaveformEdit;
    }

    private void OnIrWaveSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblIrCutStart == null) return;
        int[] v =
        [
            (int)Math.Round(SldIrCutStart.Value),
            (int)Math.Round(SldIrCutEnd.Value),
            (int)Math.Round(SldIrShift1.Value),
            (int)Math.Round(SldIrShift2.Value),
            (int)Math.Round(SldIrShift3.Value),
            (int)Math.Round(SldIrShift4.Value)
        ];
        LblIrCutStart.Text = $"{v[0]} dB"; LblIrCutEnd.Text = $"{v[1]} dB";
        LblIrShift1.Text = $"{v[2]}"; LblIrShift2.Text = $"{v[3]}"; LblIrShift3.Text = $"{v[4]}"; LblIrShift4.Text = $"{v[5]}";
        _config.SetConvolverWaveEdit(v);
        TxtIrWaveEdit.Text = _config.ConvolverWaveformEdit;
        SchedulePublish();
    }

    private void OnBrowseIr(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_Ir", "*.wav;*.irs;*.flac") };
        if (dlg.ShowDialog() == true) { TxtIrPath.Text = dlg.FileName; ApplyIrNow(); }
    }

    private void OnConvolverOptChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents || CmbIrOpt == null) return;
        _config.ConvolverOptimizationMode = Math.Max(0, CmbIrOpt.SelectedIndex);
        if (!string.IsNullOrWhiteSpace(TxtIrPath.Text))
            ApplyIrNow();
        else
            SchedulePublish();
    }

    private void OnApplyIrClick(object sender, RoutedEventArgs e) => ApplyIrNow();

    private void OnBundledIrDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LstBundledIr.SelectedItem is ListBoxItem item && item.Tag is string path)
        {
            TxtIrPath.Text = path;
            ApplyIrNow();
        }
    }

    private void ApplyIrNow()
    {
        string rawPath = TxtIrPath.Text.Trim();
        if (string.IsNullOrEmpty(rawPath))
        {
            _config.ConvolverFile = "";
            _config.ConvolverOptimizationMode = Math.Max(0, CmbIrOpt.SelectedIndex);
            _config.ConvolverWaveformEdit = TxtIrWaveEdit.Text.Trim();
            _irWavePeaks = [];
            _lastConvWaveState = 0;
            UpdateConvolverInfoText();
            RedrawIrWaveform();
            SchedulePublish();
            return;
        }

        if (!TryStageAssetForUi(rawPath, "irs", out var staged))
        {
            _irWavePeaks = [];
            _lastConvWaveState = -1;
            UpdateConvolverInfoText();
            RedrawIrWaveform();
            return;
        }

        if (!string.Equals(staged, rawPath, StringComparison.Ordinal))
        {
            TxtIrPath.Text = staged;
        }
        _config.ConvolverFile = staged;
        _config.ConvolverOptimizationMode = Math.Max(0, CmbIrOpt.SelectedIndex);
        _config.ConvolverWaveformEdit = TxtIrWaveEdit.Text.Trim();
        int targetSr = _lastTelemetry?.SampleRate > 0 ? (int)_lastTelemetry.SampleRate : 48000;
        var wave = NativeUiBridge.ReadIrWaveform(_config.ConvolverFile, targetSr, _config.ConvolverOptimizationMode, _config.GetConvolverWaveEdit(), 180);
        if (wave.Ok)
        {
            _irWavePeaks = wave.Peaks;
            _lastConvWaveState = 1;
            _lastConvWaveCh = wave.Channels;
            _lastConvWaveFrames = wave.Frames;
        }
        else
        {
            _irWavePeaks = [];
            _lastConvWaveState = -1;
        }
        UpdateConvolverInfoText();
        RedrawIrWaveform();
        SchedulePublish();
    }

    private void UpdateConvolverInfoText()
    {
        if (TxtIrInfo == null) return;
        if (_lastTelemetry != null && _lastTelemetry.ConvolverFrames > 0)
            TxtIrInfo.Text = Loc.F("S_Conv_StatusLoadedApo", _lastTelemetry.ConvolverChannels, _lastTelemetry.ConvolverFrames);
        else if (_lastConvWaveState == 1)
            TxtIrInfo.Text = Loc.F("S_Conv_StatusOk", _lastConvWaveCh, _lastConvWaveFrames);
        else if (_lastConvWaveState == -1)
            TxtIrInfo.Text = Loc.T("S_Conv_StatusInvalid");
        else
            TxtIrInfo.Text = Loc.T("S_Conv_StatusUnloaded");
    }

    private void OnIrWaveCanvasResized(object sender, SizeChangedEventArgs e) { if (_isUiReady) RedrawIrWaveform(); }

    private void RedrawIrWaveform()
    {
        CanvasIrWave.Children.Clear();
        double w = CanvasIrWave.ActualWidth;
        double h = CanvasIrWave.ActualHeight;
        if (w < 20 || h < 16) return;

        double midY = h / 2.0;
        var primary = new SolidColorBrush((Color)System.Windows.Application.Current.Resources["M3PrimaryColor"]);
        CanvasIrWave.Children.Add(new Line { X1 = 0, X2 = w, Y1 = midY, Y2 = midY, Stroke = Res("M3Outline"), StrokeThickness = 0.8, Opacity = 0.5 });

        if (_irWavePeaks.Length == 0)
        {
            var hint = new TextBlock { Text = Loc.T("S_Conv_WaveHint"), FontSize = 11 };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            Canvas.SetLeft(hint, 12); Canvas.SetTop(hint, midY - 8);
            CanvasIrWave.Children.Add(hint);
            return;
        }

        double step = w / _irWavePeaks.Length;
        for (int i = 0; i < _irWavePeaks.Length; i++)
        {
            double x = i * step + step * 0.5;
            double amp = Math.Clamp(_irWavePeaks[i], 0f, 1f) * (midY - 6);
            CanvasIrWave.Children.Add(new Line
            {
                X1 = x, X2 = x,
                Y1 = midY - Math.Max(0.8, amp),
                Y2 = midY + Math.Max(0.8, amp),
                Stroke = primary, StrokeThickness = Math.Max(1.0, step * 0.65)
            });
        }
    }

    private int GetSelectedIrSampleRate()
    {
        if (CmbIrSampleRate.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int sr))
            return sr;
        return 48000;
    }

    private void UpdateIrRateTextBox()
    {
        int sr = GetSelectedIrSampleRate();
        TxtIrSrPath.Text = _config.ConvolverSampleRateFiles.TryGetValue(sr, out var p) ? p : Loc.T("S_Conv_PerSrDefault");
    }

    private void OnIrSampleRateSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady) return;
        UpdateIrRateTextBox();
    }

    private void OnAssignIrForRateClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_Ir", "*.wav;*.irs;*.flac") };
        if (dlg.ShowDialog() == true)
        {
            int sr = GetSelectedIrSampleRate();
            if (!TryStageAssetForUi(dlg.FileName, "irs", out var staged))
                return;
            _config.ConvolverSampleRateFiles[sr] = staged;
            UpdateIrRateTextBox();
            SchedulePublish();
            TxtFooter.Text = Loc.F("S_Footer_IrSrAssigned", sr, System.IO.Path.GetFileName(staged));
        }
    }

    private void OnClearIrForRateClick(object sender, RoutedEventArgs e)
    {
        int sr = GetSelectedIrSampleRate();
        _config.ConvolverSampleRateFiles.Remove(sr);
        UpdateIrRateTextBox();
        SchedulePublish();
    }

    // ---- Liveprog EEL2 + Structured Android Script Properties ----
    private void OnLiveprogToggle(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.LiveprogEnable = ChkLiveprog.IsChecked == true;
        RefreshActiveChainOverview();
        _ipc.PublishConfig(_config, forceLiveprogReload: true);
    }

    private void OnBundledEelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        if (CmbBundledEel.SelectedItem is ComboBoxItem item && item.Tag is string path && File.Exists(path))
        {
            string code = File.ReadAllText(path, Encoding.UTF8);
            TxtEelCode.Text = code;
            ParseAndRenderEelProperties(code, path);
            SaveAndCompileLiveprog(code, path);
        }
    }

    private void OnBrowseEel(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_Eel", "*.eel") };
        if (dlg.ShowDialog() == true)
        {
            string code = File.ReadAllText(dlg.FileName, Encoding.UTF8);
            TxtEelCode.Text = code;
            ParseAndRenderEelProperties(code, dlg.FileName);
            SaveAndCompileLiveprog(code, dlg.FileName);
        }
    }

    private void OnEelFreezeToggle(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady) return;
        _ipc.SetLiveprogFreeze(ChkEelFreeze.IsChecked == true);
    }

    private void ParseAndRenderEelProperties(string code, string path)
    {
        _currentEelDoc = EelScriptParser.Parse(code, path);
        string meta = _currentEelDoc.Description;
        if (_currentEelDoc.Tags.Count > 0) meta = Loc.F("S_Live_TagsPrefix", meta, string.Join(", ", _currentEelDoc.Tags));
        if (!string.IsNullOrWhiteSpace(meta)) TxtEelMeta.Text = meta;

        BtnEelRestoreDefaults.Visibility = _currentEelDoc.HasDefaults ? Visibility.Visible : Visibility.Collapsed;
        PanelEelProps.Children.Clear();

        if (_currentEelDoc.Properties.Count == 0)
        {
            var none = new TextBlock { Text = Loc.T("S_Live_NoProps"), FontSize = 11.5 };
            none.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            PanelEelProps.Children.Add(none);
            return;
        }

        foreach (var prop in _currentEelDoc.Properties)
        {
            if (prop is EelListProperty lp)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                var lbl = new TextBlock { Text = lp.Description, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
                var cmb = new System.Windows.Controls.ComboBox { SelectedIndex = lp.Value };
                foreach (var opt in lp.Options) cmb.Items.Add(new ComboBoxItem { Content = opt });
                cmb.SelectedIndex = Math.Clamp(lp.Value, 0, Math.Max(0, lp.Options.Count - 1));
                cmb.SelectionChanged += (_, _) =>
                {
                    if (!_isUiReady || cmb.SelectedIndex < 0) return;
                    lp.Value = cmb.SelectedIndex;
                    ApplyEelPropertyEdit(lp);
                };
                sp.Children.Add(lbl);
                sp.Children.Add(cmb);
                PanelEelProps.Children.Add(sp);
            }
            else if (prop is EelNumberRangeProperty np)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                var top = new DockPanel();
                var valLbl = new TextBlock { Text = np.ValueAsString(), FontSize = 11.5 };
                DockPanel.SetDock(valLbl, Dock.Right);
                top.Children.Add(valLbl);
                var dLbl = new TextBlock { Text = np.Description, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
                dLbl.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
                top.Children.Add(dLbl);

                var sld = new Slider
                {
                    Style = (Style)FindResource("M3Slider"),
                    Minimum = np.Min, Maximum = np.Max, Value = np.Value,
                    SmallChange = np.Step, TickFrequency = np.Step,
                    IsSnapToTickEnabled = np.IsInt
                };
                sld.ValueChanged += (_, _) => { np.Value = sld.Value; valLbl.Text = np.ValueAsString(); };
                sld.PreviewMouseUp += (_, _) => ApplyEelPropertyEdit(np);
                sp.Children.Add(top);
                sp.Children.Add(sld);
                PanelEelProps.Children.Add(sp);
            }
        }
    }

    private void ApplyEelPropertyEdit(EelProperty prop)
    {
        if (_currentEelDoc == null) return;
        string updated = EelScriptParser.UpdatePropertyInSource(TxtEelCode.Text ?? _currentEelDoc.Contents, prop);
        _currentEelDoc.Contents = updated;
        TxtEelCode.Text = updated;
        SaveAndCompileLiveprog(updated);
    }

    private void OnEelRestoreDefaultsClick(object sender, RoutedEventArgs e)
    {
        if (_currentEelDoc == null) return;
        string updated = EelScriptParser.RestoreDefaultsInSource(_currentEelDoc);
        TxtEelCode.Text = updated;
        ParseAndRenderEelProperties(updated, _currentEelDoc.FilePath);
        SaveAndCompileLiveprog(updated);
    }

    private void OnReloadLiveprogClick(object sender, RoutedEventArgs e)
    {
        string code = TxtEelCode.Text ?? "";
        ParseAndRenderEelProperties(code, _currentEelFile);
        SaveAndCompileLiveprog(code);
    }

    private void SaveAndCompileLiveprog(string code, string? candidateFilePath = null)
    {
        int targetSr = _lastTelemetry?.SampleRate > 0 ? (int)_lastTelemetry.SampleRate : 48000;
        var res = NativeUiBridge.ValidateLiveprog(code, targetSr);
        TxtEelLog.Text = Loc.F("S_Live_LogFormat", res.StatusCode, res.ErrorMessage, res.LogOutput);

        PanelEelVars.Children.Clear();
        foreach (var v in res.Variables.Take(40))
        {
            string varName = v.Name;
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            var top = new DockPanel();
            var valLbl = new TextBlock { Text = v.Value.ToString("0.###", CultureInfo.InvariantCulture), FontSize = 11 };
            DockPanel.SetDock(valLbl, Dock.Right);
            top.Children.Add(valLbl);
            var nLbl = new TextBlock { Text = varName, FontSize = 11.5 };
            nLbl.SetResourceReference(TextBlock.ForegroundProperty, "M3TextSecondary");
            top.Children.Add(nLbl);
            double abs = Math.Max(1.0, Math.Abs(v.Value) * 2.0);
            var sld = new Slider { Style = (Style)FindResource("M3Slider"), Minimum = -abs, Maximum = abs, Value = v.Value };
            sld.ValueChanged += (_, _) =>
            {
                valLbl.Text = sld.Value.ToString("0.###", CultureInfo.InvariantCulture);
                _ipc.SetEelVariable(varName, (float)sld.Value);
            };
            sp.Children.Add(top);
            sp.Children.Add(sld);
            PanelEelVars.Children.Add(sp);
        }

        if (res.StatusCode <= 0)
            return;

        string targetDir = System.IO.Path.Combine(JamesDspPaths.DataDirectory, "liveprog");
        string fileBasis = !string.IsNullOrEmpty(candidateFilePath) ? candidateFilePath : _currentEelFile;
        string savePath = string.IsNullOrEmpty(fileBasis)
            ? System.IO.Path.Combine(targetDir, "custom.eel")
            : System.IO.Path.Combine(targetDir, System.IO.Path.GetFileName(fileBasis));
        string tmpPath = savePath + ".tmp";

        try
        {
            Directory.CreateDirectory(targetDir);
            File.WriteAllText(tmpPath, code, new UTF8Encoding(false));
            File.Move(tmpPath, savePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
            }
            catch { }

            TxtEelLog.Text = Loc.F("S_Live_LogFormat", res.StatusCode, ex.Message, res.LogOutput);
            TxtFooter.Text = Loc.F("S_Footer_AssetStageFailed", ex.Message);
            return;
        }

        _config.LiveprogFile = savePath;
        _currentEelFile = savePath;
        _ipc.PublishConfig(_config, forceLiveprogReload: true);
    }

    // ---- Tube (-3..+12 dB) / Stereo / Crossfeed / Reverb (19 Presets) ----
    private void OnTubeChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.TubeEnable = ChkTube.IsChecked == true;
        SetHeaderActiveTint(HdrTube, _config.TubeEnable);
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void OnTubeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblTubeDrive == null) return;
        double db = SldTubeDrive.Value;
        _config.TubePregain = (float)(db * 100.0);
        LblTubeDrive.Text = $"{db:0.00} dB";
        SchedulePublish();
    }

    private void OnStereoChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.StereoWideEnable = ChkStereoWide.IsChecked == true;
        SetHeaderActiveTint(HdrStereo, _config.StereoWideEnable);
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void UpdateStereoLabel()
    {
        if (LblStereoLevel == null) return;
        float v = _config.StereoWideLevel;
        string desc = v < 38 ? Loc.T("S_Stereo_VeryNarrow")
            : v < 48 ? Loc.T("S_Stereo_Narrow")
            : v <= 52 ? Loc.T("S_Stereo_None")
            : v < 68 ? Loc.T("S_Stereo_Wide")
            : Loc.T("S_Stereo_VeryWide");
        LblStereoLevel.Text = $"{v:0} ({desc})";
    }

    private void OnStereoSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblStereoLevel == null) return;
        _config.StereoWideLevel = (float)SldStereoLevel.Value;
        UpdateStereoLabel();
        SchedulePublish();
    }

    private void OnCrossfeedChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.CrossfeedEnable = ChkCrossfeed.IsChecked == true;
        SetHeaderActiveTint(HdrCrossfeed, _config.CrossfeedEnable);
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void OnCrossfeedOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents || CmbCrossfeedMode == null) return;
        _config.CrossfeedMode = CmbCrossfeedMode.SelectedIndex == 6 ? 99 : Math.Max(0, CmbCrossfeedMode.SelectedIndex);
        SchedulePublish();
    }

    private void OnCrossfeedSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUiReady || _suppressUiEvents || LblBs2bFcut == null || LblBs2bFeed == null) return;
        _config.CrossfeedBs2bFcut = (int)SldBs2bFcut.Value;
        _config.CrossfeedBs2bFeed = (int)SldBs2bFeed.Value;
        LblBs2bFcut.Text = $"{_config.CrossfeedBs2bFcut} Hz";
        LblBs2bFeed.Text = $"{_config.CrossfeedBs2bFeed / 10.0:0.0} dB";
        if (_config.CrossfeedMode != 99)
        {
            _config.CrossfeedMode = 99;
            _suppressUiEvents = true;
            try
            {
                CmbCrossfeedMode.SelectedIndex = 6;
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }
        SchedulePublish();
    }

    private void OnReverbChanged(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _config.ReverbEnable = ChkReverb.IsChecked == true;
        RefreshActiveChainOverview();
        SchedulePublish();
    }

    private void SyncReverbSlidersFromConfig()
    {
        foreach (var kv in _reverbControls)
        {
            float v = kv.Value.Get();
            kv.Value.Sld.Value = Math.Clamp(v, kv.Value.Sld.Minimum, kv.Value.Sld.Maximum);
            kv.Value.ValLbl.Text = v.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }

    private void ApplyReverbPresetAndSync(int presetIdx, string label)
    {
        _config.ApplyReverbPreset(presetIdx);
        _suppressUiEvents = true;
        SyncReverbSlidersFromConfig();
        CmbReverbPreset.SelectedIndex = Math.Clamp(presetIdx, 0, DspConfigModel.OfficialReverbPresets.Length - 1);
        _suppressUiEvents = false;
        SchedulePublish();
        TxtFooter.Text = Loc.F("S_Footer_ReverbPreset", label);
    }

    private void OnReverbPresetComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        if (CmbReverbPreset.SelectedItem is ComboBoxItem item && item.Tag is int idx)
            ApplyReverbPresetAndSync(idx, item.Content?.ToString() ?? "");
    }

    private void OnReverbPresetChipClick(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || sender is not System.Windows.Controls.Button btn) return;
        int idx = int.Parse(btn.Tag?.ToString() ?? "0", CultureInfo.InvariantCulture);
        ApplyReverbPresetAndSync(idx, btn.Content?.ToString() ?? "");
    }

    // ---- Offline WAV Audition ----
    private void OnBrowseWavIn(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_Wav", "*.wav") };
        if (dlg.ShowDialog() == true)
        {
            TxtWavIn.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(TxtWavOut.Text))
                TxtWavOut.Text = System.IO.Path.ChangeExtension(dlg.FileName, null) + "_jdsp.wav";
        }
    }

    private void OnBrowseWavOut(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = BuildFileFilter("S_Filter_Wav", "*.wav", includeAll: false), DefaultExt = ".wav" };
        if (dlg.ShowDialog() == true) TxtWavOut.Text = dlg.FileName;
    }

    private void OnProcessWavClick(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(TxtWavIn.Text) || string.IsNullOrWhiteSpace(TxtWavOut.Text))
        {
            TxtWavStatus.Text = Loc.T("S_Settings_WavInvalid");
            return;
        }
        try
        {
            int rc = NativeUiBridge.ProcessWav(TxtWavIn.Text, TxtWavOut.Text, _config);
            TxtWavStatus.Text = rc == 0
                ? Loc.F("S_Settings_WavDone", TxtWavOut.Text)
                : Loc.F("S_Settings_WavFail", rc);
        }
        catch (Exception ex) { TxtWavStatus.Text = Loc.F("S_Settings_WavError", ex.Message); }
    }

    // ---- Preset & Effect Auto-Sync Helpers ----
    private void PersistActivePresetName(string name)
    {
        _activePresetName = (name ?? "").Trim();
        _uiPrefs.ActivePresetName = _activePresetName;
        try
        {
            UiPreferencesManager.Save(_uiPrefs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal: active preset remains tracked in memory for this session
            System.Diagnostics.Debug.WriteLine($"Failed to persist active preset name: {ex.Message}");
        }
    }

    private void SyncActivePresetSelection()
    {
        if (CmbQuickPreset == null) return;
        var match = _presets.FindMatchingPreset(_config, _activePresetName);
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            if (match != null)
            {
                _activePresetName = match.Name;
                int idx = _presetItems.FindIndex(p =>
                    string.Equals(p.Name, match.Name, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                {
                    if (idx + 1 < CmbQuickPreset.Items.Count)
                        CmbQuickPreset.SelectedIndex = idx + 1;
                    if (LstPresets != null && idx < LstPresets.Items.Count)
                        LstPresets.SelectedIndex = idx;
                }
                else
                {
                    if (CmbQuickPreset.Items.Count > 0)
                        CmbQuickPreset.SelectedIndex = 0;
                    if (LstPresets != null)
                        LstPresets.SelectedIndex = -1;
                }
            }
            else
            {
                if (CmbQuickPreset.Items.Count > 0)
                    CmbQuickPreset.SelectedIndex = 0;
                if (LstPresets != null)
                    LstPresets.SelectedIndex = -1;
            }
        }
        finally { _suppressUiEvents = prev; }
    }

    private void SyncReverbPresetDropdown()
    {
        if (CmbReverbPreset == null) return;
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            int matchIdx = _config.FindMatchingReverbPresetIndex();
            CmbReverbPreset.SelectedIndex = (matchIdx >= 0 && matchIdx < CmbReverbPreset.Items.Count)
                ? matchIdx
                : -1;
        }
        finally { _suppressUiEvents = prev; }
    }

    private void SyncActiveEqPresetChip()
    {
        if (_eqPresetButtons.Count == 0) return;
        string? matchName = _config.FindMatchingEqPresetName();
        foreach (var (btn, preset, _) in _eqPresetButtons)
        {
            bool isMatch = matchName != null &&
                string.Equals(preset.Name, matchName, StringComparison.OrdinalIgnoreCase);
            btn.SetResourceReference(Control.BackgroundProperty, isMatch ? "M3CardHeaderActive" : "M3ChipBg");
            btn.SetResourceReference(Control.BorderBrushProperty, isMatch ? "M3Primary" : "M3Outline");
        }
    }

    private void AutoSelectBundledEel(string? liveprogFile)
    {
        if (CmbBundledEel == null) return;
        int matchIdx = -1;
        if (!string.IsNullOrWhiteSpace(liveprogFile))
        {
            string targetName = System.IO.Path.GetFileName(liveprogFile.Trim());
            for (int i = 0; i < CmbBundledEel.Items.Count; i++)
            {
                if (CmbBundledEel.Items[i] is ComboBoxItem item &&
                    item.Tag is string bundledPath &&
                    string.Equals(System.IO.Path.GetFileName(bundledPath), targetName, StringComparison.OrdinalIgnoreCase))
                {
                    matchIdx = i;
                    break;
                }
            }
        }
        CmbBundledEel.SelectedIndex = matchIdx;
    }

    private static bool IsStagedBundledFileName(string fileName, string bundledName)
    {
        if (fileName.Length != 9 + bundledName.Length || fileName[8] != '_')
            return false;
        for (int i = 0; i < 8; i++)
        {
            if (!char.IsAsciiHexDigit(fileName[i]))
                return false;
        }
        return fileName.AsSpan(9).Equals(bundledName.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    private void AutoSelectBundledIr(string? convolverFile)
    {
        if (LstBundledIr == null) return;
        int matchIdx = -1;
        if (!string.IsNullOrWhiteSpace(convolverFile))
        {
            string raw = convolverFile.Trim();
            for (int i = 0; i < LstBundledIr.Items.Count; i++)
            {
                if (LstBundledIr.Items[i] is ListBoxItem item &&
                    item.Tag is string bundledPath &&
                    string.Equals(raw, bundledPath, StringComparison.OrdinalIgnoreCase))
                {
                    matchIdx = i;
                    break;
                }
            }

            if (matchIdx < 0)
            {
                string targetName = System.IO.Path.GetFileName(raw);
                for (int i = 0; i < LstBundledIr.Items.Count; i++)
                {
                    if (LstBundledIr.Items[i] is ListBoxItem item && item.Tag is string bundledPath)
                    {
                        string bundledName = System.IO.Path.GetFileName(bundledPath);
                        if (string.Equals(targetName, bundledName, StringComparison.OrdinalIgnoreCase) ||
                            IsStagedBundledFileName(targetName, bundledName))
                        {
                            matchIdx = i;
                            break;
                        }
                    }
                }
            }
        }
        LstBundledIr.SelectedIndex = matchIdx;
    }

    // ---- Presets & ZIP Backup/Restore ----
    private void RefreshPresetList()
    {
        _presetItems = _presets.ListPresets().Select(p => (p.Name, p.FilePath)).ToList();
        LstPresets.Items.Clear();
        foreach (var p in _presetItems)
            LstPresets.Items.Add(new ListBoxItem { Content = p.Name, Tag = p.FilePath });

        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            CmbQuickPreset.Items.Clear();
            CmbQuickPreset.Items.Add(new ComboBoxItem { Content = Loc.T("S_Top_QuickPresetPlaceholder") });
            foreach (var p in _presetItems)
                CmbQuickPreset.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.FilePath });
            CmbQuickPreset.Items.Add(new ComboBoxItem
            {
                Content = Loc.T("S_Top_QuickPresetManage"),
                Tag = "__manage__"
            });
        }
        finally { _suppressUiEvents = prev; }

        SyncActivePresetSelection();
    }

    private void OnQuickPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        if (CmbQuickPreset.SelectedItem is ComboBoxItem ci &&
            string.Equals(ci.Tag as string, "__manage__", StringComparison.Ordinal))
        {
            SyncActivePresetSelection();
            SelectNav("Presets");
            TxtPresetName.Focus();
            return;
        }
        int idx = CmbQuickPreset.SelectedIndex;
        if (idx <= 0 || idx > _presetItems.Count) return;
        var chosen = _presetItems[idx - 1];
        LoadPresetFile(chosen.FilePath, chosen.Name, isSavedPreset: true);
    }

    private void LoadPresetFile(string path, string displayName, bool isSavedPreset = false)
    {
        _config = _presets.LoadPreset(path);
        SyncControlsFromConfig();
        UpdateAllCardVisualStates();
        UpdatePowerPillVisual();
        RefreshActiveChainOverview();
        RedrawEqCurve(); RedrawCompCurve(); RedrawGraphicEqCurve(); RedrawPeqCurve();
        _ipc.PublishConfig(_config, forceLiveprogReload: true);

        bool trackAsSaved = isSavedPreset;
        string trackedName = displayName;
        if (!trackAsSaved && !string.IsNullOrWhiteSpace(path))
        {
            try
            {
                string fullPath = System.IO.Path.GetFullPath(path);
                string presetsRoot = System.IO.Path.GetFullPath(_presets.PresetsDirectory)
                    .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)
                    + System.IO.Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(presetsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    trackAsSaved = true;
                    trackedName = System.IO.Path.GetFileNameWithoutExtension(fullPath);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
            {
                trackAsSaved = false;
            }
        }

        if (trackAsSaved)
            PersistActivePresetName(trackedName);
        SyncActivePresetSelection();
        TxtFooter.Text = Loc.F("S_Footer_PresetLoaded", displayName);
    }

    private void OnSavePresetClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtPresetName.Text))
        {
            TxtFooter.Text = Loc.T("S_Footer_PresetSaveEmpty");
            return;
        }
        string savedPath = _presets.SavePreset(TxtPresetName.Text, _config);
        string savedName = System.IO.Path.GetFileNameWithoutExtension(savedPath);
        PersistActivePresetName(savedName);
        RefreshPresetList();
        TxtFooter.Text = Loc.F("S_Footer_PresetSaved", savedName);
    }

    private void OnLoadPresetClick(object sender, RoutedEventArgs e)
    {
        if (LstPresets.SelectedItem is ListBoxItem item && item.Tag is string path)
            LoadPresetFile(path, item.Content?.ToString() ?? System.IO.Path.GetFileNameWithoutExtension(path), isSavedPreset: true);
    }

    private void OnDeletePresetClick(object sender, RoutedEventArgs e)
    {
        if (LstPresets.SelectedItem is ListBoxItem item && item.Tag is string path)
        {
            string deletedName = item.Content?.ToString() ?? System.IO.Path.GetFileNameWithoutExtension(path);
            _presets.DeletePreset(path);
            if (string.Equals(deletedName, _activePresetName, StringComparison.OrdinalIgnoreCase))
                PersistActivePresetName("");
            RefreshPresetList();
        }
    }

    private void OnImportPresetClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_Conf", "*.conf") };
        if (dlg.ShowDialog() == true)
            LoadPresetFile(dlg.FileName, System.IO.Path.GetFileName(dlg.FileName));
    }

    private void OnExportPresetClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = BuildFileFilter("S_Filter_Conf", "*.conf", includeAll: false), DefaultExt = ".conf" };
        if (dlg.ShowDialog() == true) _config.SaveToFileAtomic(dlg.FileName);
    }

    private void OnCreateBackupZipClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = BuildFileFilter("S_Filter_Backup", "*.zip", includeAll: false), DefaultExt = ".zip", FileName = $"JamesDSP_Backup_{DateTime.Now:yyyyMMdd_HHmm}.zip" };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                int n = BackupManager.CreateBackupZip(dlg.FileName);
                TxtBackupStatus.Text = Loc.F("S_Presets_BackupOk", n);
            }
            catch (Exception ex) { TxtBackupStatus.Text = Loc.F("S_Presets_BackupFail", ex.Message); }
        }
    }

    private void OnRestoreBackupZipClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_Backup", "*.zip", includeAll: false) };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                int n = BackupManager.RestoreBackupZip(dlg.FileName);
                _config = DspConfigModel.LoadFromFile(JamesDspPaths.AudioConfPath);
                SyncControlsFromConfig();
                UpdateAllCardVisualStates();
                UpdatePowerPillVisual();
                RefreshPresetList();
                RefreshActiveChainOverview();
                RedrawEqCurve(); RedrawCompCurve(); RedrawGraphicEqCurve(); RedrawPeqCurve();
                _ipc.PublishConfig(_config, forceLiveprogReload: true);
                TxtBackupStatus.Text = Loc.F("S_Presets_RestoreOk", n);
            }
            catch (Exception ex) { TxtBackupStatus.Text = Loc.F("S_Presets_RestoreFail", ex.Message); }
        }
    }

    // ---- Windows APO Device Manager & Convolver Benchmark ----
    private void RefreshAudioDevices()
    {
        try
        {
            _devices = AudioDeviceInspector.EnumerateRenderEndpoints();
            RenderAudioDeviceListItems();
            if (CmbApoMode.SelectedIndex < 0)
                CmbApoMode.SelectedIndex = 0;
            var def = GetDefaultDevice();
            if (def != null && string.IsNullOrEmpty(_lastDefaultDeviceGuid))
                _lastDefaultDeviceGuid = def.Guid;
            UpdateDeviceProfileCard();
        }
        catch (Exception ex) { TxtDiagnose.Text = Loc.F("S_Devices_EnumFail", ex.Message); }
    }

    private void RenderAudioDeviceListItems()
    {
        if (LstAudioDevices == null) return;
        int prevSel = LstAudioDevices.SelectedIndex;
        LstAudioDevices.Items.Clear();
        foreach (var d in _devices)
        {
            string badges = "";
            if (d.IsDefault) badges += " " + Loc.T("S_Devices_BadgeDefault");
            if (d.IsActive) badges += " " + Loc.T("S_Devices_BadgeActive");
            if (d.IsJamesDspInstalled) badges += " " + Loc.F("S_Devices_BadgeInstalled", d.InstalledMode);
            if (d.IsEqualizerApoInstalled) badges += " [EqualizerAPO]";
            LstAudioDevices.Items.Add($"{d.Name} ({d.Description}){badges}\n{d.Guid}");
        }
        if (LstAudioDevices.Items.Count > 0)
            LstAudioDevices.SelectedIndex = Math.Clamp(prevSel >= 0 ? prevSel : 0, 0, LstAudioDevices.Items.Count - 1);
    }

    private void OnRefreshDevicesClick(object sender, RoutedEventArgs e) => RefreshAudioDevices();

    private void OnRegisterDllClick(object sender, RoutedEventArgs e)
    {
        string dllPath = System.IO.Path.Combine(AppContext.BaseDirectory, "JamesDSPAPO.dll");
        if (!File.Exists(dllPath))
        {
            MessageBox.Show(Loc.F("S_Dialog_MissingFileMsg", dllPath), Loc.T("S_Dialog_MissingFileTitle"));
            return;
        }
        var res = ConfiguratorLauncher.RunElevatedDetailed($"--register-dll \"{dllPath}\"");
        TxtDiagnose.Text = Loc.F("S_Devices_RegisterResult", res.Ok ? Loc.T("S_Devices_ResultOk") : Loc.T("S_Devices_ResultFail"), FormatElevatedResult(res));
        RefreshAudioDevices();
    }

    private void OnUnregisterDllClick(object sender, RoutedEventArgs e)
    {
        var res = ConfiguratorLauncher.RunElevatedDetailed("--unregister-dll");
        TxtDiagnose.Text = Loc.F("S_Devices_UnregisterResult", res.Ok ? Loc.T("S_Devices_ResultOk") : Loc.T("S_Devices_ResultFail"), FormatElevatedResult(res));
        RefreshAudioDevices();
    }

    private void OnRestartAudioClick(object sender, RoutedEventArgs e)
    {
        var res = ConfiguratorLauncher.RunElevatedDetailed("--restart-audio");
        TxtDiagnose.Text = Loc.F("S_Devices_RestartResult", res.Ok ? Loc.T("S_Devices_ResultOk") : Loc.T("S_Devices_ResultFail"), FormatElevatedResult(res));
    }

    private async void OnInstallDeviceClick(object sender, RoutedEventArgs e)
    {
        int idx = LstAudioDevices.SelectedIndex;
        if (idx < 0 || idx >= _devices.Count) return;
        string guid = _devices[idx].Guid;
        string mode = CmbApoMode.SelectedIndex switch
        {
            0 => "auto",
            1 => "composite-mfx",
            2 => "composite-efx",
            3 => "direct-mfx",
            4 => "direct-efx",
            5 => "direct-sfx",
            _ => "auto"
        };

        var installBtn = sender as System.Windows.Controls.Button;
        if (installBtn != null) installBtn.IsEnabled = false;
        TxtDiagnose.Text = mode == "auto"
            ? Loc.T("S_Devices_InstallingAuto")
            : Loc.F("S_Devices_InstallingMode", mode);

        try
        {
            var res = await Task.Run(() =>
                ConfiguratorLauncher.RunElevatedDetailed($"--install-device \"{guid}\" --mode {mode}", timeoutMs: 120_000));
            string diag = res.Ok ? "\n\n" + await Task.Run(ConfiguratorLauncher.RunDiagnoseReadOnly) : "";
            TxtDiagnose.Text = Loc.F("S_Devices_InstallResult", mode, res.Ok ? Loc.T("S_Devices_ResultOk") : Loc.T("S_Devices_ResultFail"), FormatElevatedResult(res), diag);
            RefreshAudioDevices();
        }
        finally
        {
            if (installBtn != null) installBtn.IsEnabled = true;
        }
    }

    private void OnUninstallDeviceClick(object sender, RoutedEventArgs e)
    {
        int idx = LstAudioDevices.SelectedIndex;
        if (idx < 0 || idx >= _devices.Count) return;
        var res = ConfiguratorLauncher.RunElevatedDetailed($"--uninstall-device \"{_devices[idx].Guid}\"");
        TxtDiagnose.Text = Loc.F("S_Devices_UninstallResult", res.Ok ? Loc.T("S_Devices_ResultOk") : Loc.T("S_Devices_ResultFail"), FormatElevatedResult(res));
        RefreshAudioDevices();
    }

    private void OnDiagnoseClick(object sender, RoutedEventArgs e) =>
        TxtDiagnose.Text = ConfiguratorLauncher.RunDiagnoseReadOnly();

    private async void OnRunBenchmarkClick(object sender, RoutedEventArgs e)
    {
        BtnRunBenchmark.IsEnabled = false;
        TxtDiagnose.Text = Loc.T("S_Devices_BenchRunning");
        try
        {
            var res = await Task.Run(NativeUiBridge.RunBenchmark);
            if (res.Ok)
            {
                var sb = new StringBuilder();
                sb.AppendLine(Loc.T("S_Devices_BenchDone"));
                for (int i = 0; i < res.C0.Length; i++)
                    sb.AppendLine($"  Block {64 << i,5}: c0={res.C0[i]:E3}  c1={res.C1[i]:E3}");
                TxtDiagnose.Text = sb.ToString();
            }
            else TxtDiagnose.Text = Loc.T("S_Devices_BenchFail");
        }
        catch (Exception ex) { TxtDiagnose.Text = Loc.F("S_Devices_BenchError", ex.Message); }
        finally { BtnRunBenchmark.IsEnabled = true; }
    }

    // ---- GitHub Feedback & Diagnostics ----
    private FeedbackDiagnostics CollectFeedbackDiagnostics()
    {
        var active = new List<string>();
        if (_config.CompanderEnable) active.Add("Compander");
        if (_config.BassEnable) active.Add("BassBoost");
        if (_config.ToneEnable) active.Add("MultimodalEQ");
        if (_config.PeqEnable) active.Add("PEQ");
        if (_config.GraphicEqEnable) active.Add("GraphicEQ");
        if (_config.DdcEnable) active.Add("ViPER-DDC");
        if (_config.ConvolverEnable) active.Add("Convolver");
        if (_config.LiveprogEnable) active.Add("Liveprog");
        if (_config.TubeEnable) active.Add("VacuumTube");
        if (_config.StereoWideEnable) active.Add("StereoWide");
        if (_config.CrossfeedEnable) active.Add("Crossfeed");
        if (_config.ReverbEnable) active.Add("Reverb");

        var def = GetDefaultDevice();
        var t = _lastTelemetry;
        return new FeedbackDiagnostics(
            AppVersion: _appVersion,
            OsVersion: Environment.OSVersion.VersionString,
            UiLanguage: Loc.CurrentLanguage,
            ApoLive: t?.IsApoLive ?? false,
            DllRegistered: _cachedDllRegistered,
            SampleRate: t?.SampleRate ?? 0,
            Channels: t?.ChannelCount ?? 0,
            LastProcessUs: t?.LastProcessUs ?? 0,
            InstalledMode: def?.InstalledMode ?? "N/A",
            ActiveModulesSummary: active.Count > 0 ? string.Join(", ", active) : "None",
            DefaultEndpointName: def?.Name ?? "N/A");
    }

    private void OpenExternalUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true
            });
            string msg = Loc.T("S_Footer_FeedbackOpened");
            if (TxtFeedbackStatus != null) TxtFeedbackStatus.Text = msg;
            TxtFooter.Text = msg;
        }
        catch (Exception ex)
        {
            string err = Loc.F("S_Dialog_OpenBrowserFail", ex.Message);
            if (TxtFeedbackStatus != null) TxtFeedbackStatus.Text = err;
            TxtFooter.Text = err;
        }
    }

    private void OpenGitHubFeedback(FeedbackKind kind)
    {
        string url = FeedbackHelper.BuildGitHubIssueUrl(kind, CollectFeedbackDiagnostics());
        OpenExternalUrl(url);
    }

    private void CopyDiagnosticsToClipboard()
    {
        try
        {
            string md = FeedbackHelper.BuildDiagnosticsMarkdown(CollectFeedbackDiagnostics());
            System.Windows.Clipboard.SetText(md);
            if (TxtFeedbackStatus != null)
                TxtFeedbackStatus.Text = Loc.T("S_Settings_FeedbackDiagCopied");
            TxtFooter.Text = Loc.T("S_Footer_DiagCopied");
        }
        catch (ExternalException ex)
        {
            string err = Loc.F("S_Settings_FeedbackClipboardFail", ex.Message);
            if (TxtFeedbackStatus != null) TxtFeedbackStatus.Text = err;
            TxtFooter.Text = err;
        }
    }

    private void OnFeedbackButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        var menu = new System.Windows.Controls.ContextMenu
        {
            PlacementTarget = btn,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        var miBug = new System.Windows.Controls.MenuItem { Header = Loc.T("S_Top_FeedbackReportBug") };
        miBug.Click += (_, _) => OpenGitHubFeedback(FeedbackKind.BugReport);
        var miSuggest = new System.Windows.Controls.MenuItem { Header = Loc.T("S_Top_FeedbackSuggest") };
        miSuggest.Click += (_, _) => OpenGitHubFeedback(FeedbackKind.FeatureSuggestion);
        var miCopy = new System.Windows.Controls.MenuItem { Header = Loc.T("S_Top_FeedbackCopyDiag") };
        miCopy.Click += (_, _) => CopyDiagnosticsToClipboard();
        var miIssues = new System.Windows.Controls.MenuItem { Header = Loc.T("S_Top_FeedbackOpenIssues") };
        miIssues.Click += (_, _) => OpenExternalUrl(FeedbackHelper.IssuesUrl);

        menu.Items.Add(miBug);
        menu.Items.Add(miSuggest);
        menu.Items.Add(new Separator());
        menu.Items.Add(miCopy);
        menu.Items.Add(miIssues);
        menu.IsOpen = true;
    }

    private void OnFeedbackBugClick(object sender, RoutedEventArgs e) => OpenGitHubFeedback(FeedbackKind.BugReport);
    private void OnFeedbackFeatureClick(object sender, RoutedEventArgs e) => OpenGitHubFeedback(FeedbackKind.FeatureSuggestion);
    private void OnFeedbackCopyDiagClick(object sender, RoutedEventArgs e) => CopyDiagnosticsToClipboard();
    private void OnFeedbackIssuesClick(object sender, RoutedEventArgs e) => OpenExternalUrl(FeedbackHelper.IssuesUrl);

    // ---- Auto Update & User-Choice Update Flow ----
    private void LoadAndSyncUpdateSettings()
    {
        _updateSettings = UpdateManager.LoadSettings();
        ChkAutoUpdate.IsChecked = _updateSettings.AutoCheckOnStartup;
        TxtUpdateFeedUrl.Text = _updateSettings.UpdateFeedUrl;
        TxtCurrentVersion.Text = Loc.F("S_Settings_CurrentVersion", _appVersion);
        RefreshIdleUpdateStatusText();
    }

    private void RefreshIdleUpdateStatusText()
    {
        if (TxtUpdateStatus == null) return;
        if (string.IsNullOrWhiteSpace(_updateSettings.UpdateFeedUrl))
        {
            TxtUpdateStatus.Text = Loc.T("S_Settings_UpdateNotConfigured");
        }
        else if (_updateSettings.LastCheckedUtc.HasValue)
        {
            TxtUpdateStatus.Text = Loc.F("S_Settings_UpdateLastChecked", _updateSettings.LastCheckedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        }
        else
        {
            TxtUpdateStatus.Text = Loc.T("S_Settings_UpdateConfigured");
        }
    }

    private async Task RunStartupUpdateCheckAsync()
    {
        if (!_updateSettings.AutoCheckOnStartup) return;
        if (string.IsNullOrWhiteSpace(_updateSettings.UpdateFeedUrl)) return;

        try
        {
            await Task.Delay(1200);
            var res = await UpdateManager.CheckForUpdatesAsync(_appVersion, manualCheck: false);
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => ApplyUpdateCheckResult(res, manualCheck: false));
            }
            else
            {
                ApplyUpdateCheckResult(res, manualCheck: false);
            }
        }
        catch (Exception ex)
        {
            TxtUpdateStatus.Text = Loc.F("S_Settings_UpdateAutoFail", ex.Message);
        }
    }

    private void ApplyUpdateCheckResult(UpdateCheckResult res, bool manualCheck)
    {
        _updateSettings = UpdateManager.LoadSettings();
        switch (res.Status)
        {
            case UpdateCheckStatus.UpdateAvailable when res.LatestRelease != null:
                _availableUpdate = res.LatestRelease;
                ShowUpdateBanner(res.LatestRelease);
                TxtUpdateStatus.Text = Loc.F("S_Settings_UpdateAvailableMsg", res.LatestRelease.Version, _appVersion);
                TxtFooter.Text = Loc.F("S_Footer_UpdateFound", res.LatestRelease.Version);
                break;

            case UpdateCheckStatus.UpToDate:
                HideUpdateBanner();
                string upToDate = Loc.F("S_Settings_UpdateUpToDate", _appVersion);
                TxtUpdateStatus.Text = upToDate;
                if (manualCheck) TxtFooter.Text = upToDate;
                break;

            case UpdateCheckStatus.Skipped:
                HideUpdateBanner();
                TxtUpdateStatus.Text = string.IsNullOrWhiteSpace(_updateSettings.SkippedVersion)
                    ? res.Message
                    : Loc.F("S_Settings_UpdateSkippedMsg", _updateSettings.SkippedVersion);
                break;

            case UpdateCheckStatus.Snoozed:
                HideUpdateBanner();
                TxtUpdateStatus.Text = _updateSettings.SnoozeUntilUtc.HasValue
                    ? Loc.F("S_Settings_UpdateSnoozedUntil", _updateSettings.SnoozeUntilUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))
                    : res.Message;
                break;

            case UpdateCheckStatus.NotConfigured:
                HideUpdateBanner();
                TxtUpdateStatus.Text = Loc.T("S_Settings_UpdateNotConfigured");
                break;

            case UpdateCheckStatus.Error:
                TxtUpdateStatus.Text = FormatUpdateErrorByCode(res.MessageCode, res.MessageDetail, res.Message);
                if (manualCheck) TxtFooter.Text = Loc.T("S_Footer_UpdateCheckFailed");
                break;
        }
    }

    private void UpdateBannerTexts(UpdateReleaseInfo release)
    {
        TxtUpdateBannerTitle.Text = Loc.F("S_Overview_UpdateBannerTitle", release.Version, _appVersion);
        var metaParts = new List<string>();
        if (release.PublishedAt.HasValue)
            metaParts.Add(Loc.F("S_Overview_UpdateMetaPublished", release.PublishedAt.Value.ToLocalTime().ToString("yyyy-MM-dd")));
        if (release.FileSizeBytes > 0)
            metaParts.Add(Loc.F("S_Overview_UpdateMetaSize", $"{release.FileSizeBytes / (1024.0 * 1024.0):F1}"));
        if (!string.IsNullOrWhiteSpace(release.ExpectedSha256))
            metaParts.Add(Loc.T("S_Overview_UpdateMetaSha"));
        TxtUpdateBannerMeta.Text = string.Join(" · ", metaParts);

        TxtUpdateBannerNotes.Text = string.IsNullOrWhiteSpace(release.ReleaseNotes)
            ? release.Title
            : release.ReleaseNotes.Trim();

        bool hasHttpPage = Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out var pageUri) &&
                           (pageUri.Scheme == "http" || pageUri.Scheme == "https");
        BtnUpdateOpenPage.Visibility = hasHttpPage ? Visibility.Visible : Visibility.Collapsed;
        BtnUpdateDownload.Content = _isDownloadingUpdate
            ? Loc.T("S_Overview_UpdateBtnCancel")
            : string.IsNullOrWhiteSpace(release.DownloadUrl)
                ? Loc.T("S_Overview_UpdateBtnGoto")
                : Loc.T("S_Overview_UpdateBtnDownload");

        BtnUpdateBadge.Content = Loc.F("S_Top_UpdateBadgeVer", release.Version);
    }

    private void ShowUpdateBanner(UpdateReleaseInfo release)
    {
        UpdateBannerTexts(release);
        BtnUpdateBadge.Visibility = Visibility.Visible;
        BannerUpdate.Visibility = Visibility.Visible;
    }

    private void HideUpdateBanner()
    {
        if (!_isDownloadingUpdate)
        {
            BannerUpdate.Visibility = Visibility.Collapsed;
            BtnUpdateBadge.Visibility = Visibility.Collapsed;
            PanelUpdateProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void OnUpdateBadgeClick(object sender, RoutedEventArgs e)
    {
        SelectNav("Overview");
        ViewOverview.ScrollToTop();
    }

    private void OnAutoUpdateToggle(object sender, RoutedEventArgs e)
    {
        if (!_isUiReady || _suppressUiEvents) return;
        _updateSettings.AutoCheckOnStartup = ChkAutoUpdate.IsChecked == true;
        UpdateManager.SaveSettings(_updateSettings);
        TxtUpdateStatus.Text = _updateSettings.AutoCheckOnStartup
            ? Loc.T("S_Settings_UpdateAutoOn")
            : Loc.T("S_Settings_UpdateAutoOff");
    }

    private void OnBrowseUpdateFeedClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = BuildFileFilter("S_Filter_UpdateManifest", "*.json") };
        if (dlg.ShowDialog() == true)
        {
            TxtUpdateFeedUrl.Text = dlg.FileName;
            SaveFeedUrlFromUi();
        }
    }

    private void OnSaveUpdateFeedClick(object sender, RoutedEventArgs e) => SaveFeedUrlFromUi();

    private void SaveFeedUrlFromUi()
    {
        _updateSettings.UpdateFeedUrl = TxtUpdateFeedUrl.Text.Trim();
        UpdateManager.SaveSettings(_updateSettings);
        TxtUpdateStatus.Text = string.IsNullOrWhiteSpace(_updateSettings.UpdateFeedUrl)
            ? Loc.T("S_Settings_UpdateFeedCleared")
            : Loc.F("S_Settings_UpdateFeedSaved", UpdateManager.ResolveFeedTarget(_updateSettings.UpdateFeedUrl));
    }

    private async void OnCheckUpdateNowClick(object sender, RoutedEventArgs e)
    {
        if (_isCheckingUpdate) return;
        _isCheckingUpdate = true;
        BtnCheckUpdateNow.IsEnabled = false;
        SaveFeedUrlFromUi();
        TxtUpdateStatus.Text = Loc.T("S_Settings_UpdateChecking");

        try
        {
            var res = await UpdateManager.CheckForUpdatesAsync(_appVersion, manualCheck: true);
            ApplyUpdateCheckResult(res, manualCheck: true);
        }
        catch (Exception ex)
        {
            TxtUpdateStatus.Text = Loc.F("S_Settings_UpdateCheckError", ex.Message);
        }
        finally
        {
            _isCheckingUpdate = false;
            BtnCheckUpdateNow.IsEnabled = true;
        }
    }

    private void OnResetUpdatePrefsClick(object sender, RoutedEventArgs e)
    {
        _updateSettings.SkippedVersion = "";
        _updateSettings.SnoozeUntilUtc = null;
        UpdateManager.SaveSettings(_updateSettings);
        TxtUpdateStatus.Text = Loc.T("S_Settings_UpdatePrefsReset");
    }

    private void OnUpdateSnoozeClick(object sender, RoutedEventArgs e)
    {
        if (_isDownloadingUpdate) return;
        _updateSettings.SnoozeUntilUtc = DateTime.UtcNow.AddHours(24);
        UpdateManager.SaveSettings(_updateSettings);
        HideUpdateBanner();
        TxtUpdateStatus.Text = Loc.F("S_Settings_UpdateSnoozedUntil", _updateSettings.SnoozeUntilUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        TxtFooter.Text = Loc.T("S_Footer_UpdateSnoozed");
    }

    private void OnUpdateSkipClick(object sender, RoutedEventArgs e)
    {
        if (_isDownloadingUpdate || _availableUpdate == null) return;
        _updateSettings.SkippedVersion = _availableUpdate.Version;
        UpdateManager.SaveSettings(_updateSettings);
        string skipped = _availableUpdate.Version;
        HideUpdateBanner();
        TxtUpdateStatus.Text = Loc.F("S_Settings_UpdateSkippedMsg", skipped);
        TxtFooter.Text = Loc.F("S_Footer_UpdateSkipped", skipped);
    }

    private void OnUpdateOpenPageClick(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate == null) return;
        string url = _availableUpdate.HtmlUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            TxtUpdateStatus.Text = Loc.T("S_Settings_UpdateNoPage");
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.F("S_Dialog_OpenBrowserFail", ex.Message), Loc.T("S_Dialog_UpdateTipTitle"));
        }
    }

    private async void OnUpdateDownloadClick(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate == null) return;

        if (_isDownloadingUpdate)
        {
            _updateDownloadCts?.Cancel();
            return;
        }

        if (string.IsNullOrWhiteSpace(_availableUpdate.DownloadUrl))
        {
            OnUpdateOpenPageClick(sender, e);
            return;
        }

        _isDownloadingUpdate = true;
        _updateDownloadCts = new CancellationTokenSource();
        PanelUpdateProgress.Visibility = Visibility.Visible;
        PrgUpdateDownload.IsIndeterminate = false;
        PrgUpdateDownload.Value = 0;
        TxtUpdateProgress.Text = Loc.T("S_Settings_UpdateConnecting");
        BtnUpdateDownload.Content = Loc.T("S_Overview_UpdateBtnCancel");
        BtnUpdateSnooze.IsEnabled = false;
        BtnUpdateSkip.IsEnabled = false;

        var progress = new Progress<(double Percent, long DownloadedBytes, long TotalBytes)>(p =>
        {
            if (p.Percent >= 0)
            {
                PrgUpdateDownload.IsIndeterminate = false;
                PrgUpdateDownload.Value = p.Percent;
                TxtUpdateProgress.Text = Loc.F(
                    "S_Settings_UpdateDownloadingPct",
                    $"{p.DownloadedBytes / (1024.0 * 1024.0):F2}",
                    $"{p.TotalBytes / (1024.0 * 1024.0):F2}",
                    $"{p.Percent:0}");
            }
            else
            {
                PrgUpdateDownload.IsIndeterminate = true;
                TxtUpdateProgress.Text = Loc.F("S_Settings_UpdateDownloading", $"{p.DownloadedBytes / (1024.0 * 1024.0):F2}");
            }
        });

        try
        {
            string installerPath = await UpdateManager.DownloadInstallerAsync(_availableUpdate, progress, _updateDownloadCts.Token);
            PrgUpdateDownload.IsIndeterminate = false;
            PrgUpdateDownload.Value = 100;
            TxtUpdateProgress.Text = Loc.F("S_Settings_UpdateDownloaded", installerPath);

            var choice = MessageBox.Show(
                Loc.F("S_Dialog_UpdateReadyMsg", _availableUpdate.Version, installerPath),
                Loc.T("S_Dialog_UpdateReadyTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (choice == MessageBoxResult.Yes)
            {
                UpdateManager.LaunchInstaller(installerPath);
                _reallyExit = true;
                Close();
            }
        }
        catch (OperationCanceledException)
        {
            TxtUpdateProgress.Text = Loc.T("S_Settings_UpdateCancelled");
        }
        catch (Exception ex)
        {
            var (code, detail) = UpdateManager.GetErrorInfo(ex);
            string errMsg = FormatUpdateErrorByCode(code, detail, ex.Message);
            TxtUpdateProgress.Text = Loc.F("S_Settings_UpdateDownloadFail", errMsg);
            MessageBox.Show(Loc.F("S_Dialog_UpdateFailMsg", errMsg), Loc.T("S_Dialog_UpdateFailTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _isDownloadingUpdate = false;
            _updateDownloadCts?.Dispose();
            _updateDownloadCts = null;
            BtnUpdateDownload.Content = Loc.T("S_Overview_UpdateBtnDownload");
            BtnUpdateSnooze.IsEnabled = true;
            BtnUpdateSkip.IsEnabled = true;
        }
    }
}
