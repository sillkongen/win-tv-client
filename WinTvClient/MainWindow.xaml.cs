using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WinTvClient.Models;
using WinTvClient.Services;

namespace WinTvClient;

public partial class MainWindow : Window
{
    // ── state ────────────────────────────────────────────────────────────────
    MpvPlayer?       _player;
    MpvHost?         _host;
    HealthChecker    _health    = new();
    AppState         _state     = AppState.Load();
    List<Channel>    _channels  = new();
    List<ChannelViewModel> _all = new();
    ObservableCollection<ChannelViewModel> _filtered = new();
    int              _curIdx    = -1;
    bool             _sidebarOn = true;
    bool             _mini;
    bool             _fullscreen;
    Size             _sizeBeforeMini;
    bool             _sidebarBeforeMini;
    bool             _sidebarBeforeFull;
    DispatcherTimer  _osdTimer  = new() { Interval = TimeSpan.FromSeconds(3) };
    DispatcherTimer  _volTimer  = new() { Interval = TimeSpan.FromMilliseconds(300) };
    string           _searchPh  = "Search channels";
    bool             _searchPh_active = true;
    string           _curGroup  = "All channels";
    bool             _hideDead;

    const double MINI_W = 552, MINI_H = 310;
    const int    SIDEBAR_W = 260;

    // ── init ─────────────────────────────────────────────────────────────────
    public MainWindow()
    {
        InitializeComponent();

        // Register converter
        Resources["DeadColorConverter"] = new DeadColorConverter();

        LstChannels.ItemsSource = _filtered;
        ChkHideDead.IsChecked   = _state.HideDead;
        _hideDead               = _state.HideDead;
        SldVolume.Value         = _state.Volume;

        _osdTimer.Tick += (_, _) => { Osd.Visibility = Visibility.Collapsed; _osdTimer.Stop(); };
        _volTimer.Tick += (_, _) => { _volTimer.Stop(); if (_player != null) _player.Volume = SldVolume.Value; };

        _health.StatusChanged += OnHealthStatusChanged;

        Loaded  += OnLoaded;
        Closing += OnClosing;
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Build mpv host
        _host = new MpvHost();
        VideoHost.Content = _host;
        _host.UpdateLayout();

        try
        {
            _player = new MpvPlayer(_host.Hwnd, debug: false);
            _player.StateChanged += OnPlayerStateChanged;
            _player.Volume = _state.Volume;
            _player.Muted  = _state.Muted;
            UpdateMuteButton();
        }
        catch (Exception ex)
        {
            ShowStatus($"mpv load failed: {ex.Message}");
        }

        // Load playlist
        var source = _state.LastSource ?? GetDefaultPlaylist();
        if (!string.IsNullOrEmpty(source))
            await LoadPlaylistAsync(source);
    }

    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _state.LastChannel = _curIdx;
        _state.Volume      = (int)SldVolume.Value;
        _state.Muted       = _player?.Muted ?? false;
        _state.HideDead    = _hideDead;
        _state.Width       = ActualWidth;
        _state.Height      = ActualHeight;
        _state.Save();

        _player?.Dispose();
        _health.Dispose();
    }

    // ── playlist ─────────────────────────────────────────────────────────────
    async Task LoadPlaylistAsync(string source)
    {
        ShowStatus("Loading playlist…");
        try
        {
            _channels = await PlaylistParser.LoadAsync(source);
            _state.LastSource = source;
        }
        catch (Exception ex)
        {
            ShowStatus($"Failed to load playlist: {ex.Message}");
            return;
        }

        BuildViewModels();
        RebuildList();
        UpdateGroupFilter();
        UpdateChannelCount();

        _health.ProbeAll(_channels);

        if (_state.LastChannel >= 0 && _state.LastChannel < _channels.Count)
            PlayChannel(_state.LastChannel);
        else if (_channels.Count > 0)
            PlayChannel(0);
    }

    void BuildViewModels()
    {
        _all = _channels
            .Select((ch, i) => new ChannelViewModel(ch, i))
            .ToList();
    }

    void RebuildList()
    {
        var query = _searchPh_active ? "" :
                    TxtSearch.Text.Trim().ToLowerInvariant();

        _filtered.Clear();
        foreach (var vm in _all)
        {
            if (_hideDead && vm.Status == StreamStatus.Dead) continue;
            if (_curGroup != "All channels" && vm.Group != _curGroup) continue;
            if (!string.IsNullOrEmpty(query) &&
                !vm.Name!.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            _filtered.Add(vm);
        }

        // Re-select current
        if (_curIdx >= 0)
        {
            var cur = _filtered.FirstOrDefault(v => v.Index == _curIdx);
            if (cur != null) LstChannels.SelectedItem = cur;
        }

        UpdateChannelCount();
    }

    void UpdateGroupFilter()
    {
        var groups = new[] { "All channels" }
            .Concat(_all.Select(v => v.Group).Where(g => !string.IsNullOrEmpty(g)).Distinct().OrderBy(g => g))
            .ToList();

        var prev = CboGroup.SelectedItem as string ?? "All channels";
        CboGroup.ItemsSource   = groups;
        CboGroup.SelectedItem  = groups.Contains(prev) ? prev : "All channels";
    }

    void UpdateChannelCount()
    {
        int total = _all.Count;
        int dead  = _all.Count(v => v.Status == StreamStatus.Dead);
        TxtChannelCount.Text = $"· {total} channels, {dead} dead";
    }

    // ── playback ─────────────────────────────────────────────────────────────
    void PlayChannel(int index)
    {
        if (_player == null || index < 0 || index >= _channels.Count) return;
        _curIdx = index;
        _player.Play(_channels[index]);
        FlashOsd(_channels[index].Name);
        // Sync list selection
        var vm = _filtered.FirstOrDefault(v => v.Index == index);
        if (vm != null) LstChannels.SelectedItem = vm;
        Placeholder.Visibility = Visibility.Collapsed;
    }

    void StepChannel(int delta)
    {
        if (_channels.Count == 0) return;
        int next = Math.Clamp(_curIdx + delta, 0, _channels.Count - 1);
        if (next != _curIdx) PlayChannel(next);
    }

    // ── health ───────────────────────────────────────────────────────────────
    void OnHealthStatusChanged(int index, StreamStatus status)
    {
        Dispatcher.InvokeAsync(() =>
        {
            var vm = _all.FirstOrDefault(v => v.Index == index);
            if (vm != null) vm.Status = status;

            if (_hideDead && status == StreamStatus.Dead)
                RebuildList();

            UpdateChannelCount();
        });
    }

    // ── player state ─────────────────────────────────────────────────────────
    void OnPlayerStateChanged(PlayerState state, string msg)
    {
        Dispatcher.InvokeAsync(() =>
        {
            BtnPlayPause.Content = state == PlayerState.Paused ? "▶" : "⏸";
            switch (state)
            {
                case PlayerState.Playing:
                    StatusOverlay.Visibility = Visibility.Collapsed;
                    break;
                case PlayerState.Loading:
                    ShowStatus("Buffering…");
                    break;
                case PlayerState.Error:
                    ShowStatus(msg);
                    break;
                case PlayerState.Idle:
                    StatusOverlay.Visibility = Visibility.Collapsed;
                    break;
            }
        });
    }

    // ── OSD / status ─────────────────────────────────────────────────────────
    void FlashOsd(string text, int seconds = 3)
    {
        OsdText.Text         = text;
        Osd.Visibility       = Visibility.Visible;
        _osdTimer.Stop();
        _osdTimer.Interval   = TimeSpan.FromSeconds(seconds);
        _osdTimer.Start();
    }

    void ShowStatus(string text)
    {
        StatusText.Text             = text;
        StatusOverlay.Visibility    = Visibility.Visible;
    }

    // ── keyboard ─────────────────────────────────────────────────────────────
    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (TxtSearch.IsFocused && e.Key != Key.Escape) return;

        switch (e.Key)
        {
            case Key.Up:    StepChannel(-1); e.Handled = true; break;
            case Key.Down:  StepChannel(+1); e.Handled = true; break;
            case Key.Space: _player?.TogglePause(); e.Handled = true; break;
            case Key.P:     ToggleMini(); e.Handled = true; break;
            case Key.F:
            case Key.F11:   ToggleFullscreen(); e.Handled = true; break;
            case Key.Tab:   ToggleSidebar(); e.Handled = true; break;
            case Key.M:     ToggleMute(); e.Handled = true; break;
            case Key.S:     ToggleSubs(); e.Handled = true; break;
            case Key.Left:  ChangeVolume(-5); e.Handled = true; break;
            case Key.Right: ChangeVolume(+5); e.Handled = true; break;
            case Key.Escape when _searchPh_active is false:
                TxtSearch.Text = _searchPh; _searchPh_active = true; RebuildList(); break;
            case Key.Escape when _fullscreen:
                ToggleFullscreen(); e.Handled = true; break;
            case Key.Escape when _mini:
                ToggleMini(); e.Handled = true; break;
            case Key.OemQuestion:
            case Key.Divide:
                TxtSearch.Focus(); break;
        }
    }

    // ── sidebar ───────────────────────────────────────────────────────────────
    void ToggleSidebar() => SetSidebar(!_sidebarOn);

    void SetSidebar(bool show)
    {
        _sidebarOn = show;
        ColSidebar.Width  = show ? new GridLength(SIDEBAR_W) : new GridLength(0);
        SidebarSep.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) LstChannels.Focus();
    }

    // ── mini / popout ─────────────────────────────────────────────────────────
    void ToggleMini() => SetMini(!_mini);

    void SetMini(bool mini)
    {
        _mini = mini;
        if (mini)
        {
            if (_fullscreen) SetFullscreen(false);
            _sizeBeforeMini   = new Size(Width, Height);
            _sidebarBeforeMini = _sidebarOn;
            Header.Visibility = Visibility.Collapsed;
            RowHeader.Height  = new GridLength(0);
            SetSidebar(false);
            Width    = MINI_W;
            Height   = MINI_H;
            Topmost  = true;
        }
        else
        {
            Header.Visibility = Visibility.Visible;
            RowHeader.Height  = new GridLength(36);
            if (_sidebarBeforeMini) SetSidebar(true);
            Width    = _sizeBeforeMini.Width;
            Height   = _sizeBeforeMini.Height;
            Topmost  = false;
        }
    }

    // ── fullscreen ────────────────────────────────────────────────────────────
    void ToggleFullscreen() => SetFullscreen(!_fullscreen);

    void SetFullscreen(bool fs)
    {
        _fullscreen = fs;
        if (fs)
        {
            _sidebarBeforeFull = _sidebarOn;
            Header.Visibility  = Visibility.Collapsed;
            RowHeader.Height   = new GridLength(0);
            SetSidebar(false);
            WindowStyle  = WindowStyle.None;
            WindowState  = WindowState.Maximized;
        }
        else
        {
            WindowState  = WindowState.Normal;
            WindowStyle  = WindowStyle.SingleBorderWindow;
            Header.Visibility = Visibility.Visible;
            RowHeader.Height  = new GridLength(36);
            if (_sidebarBeforeFull) SetSidebar(true);
        }
    }

    // ── volume / mute / subs ─────────────────────────────────────────────────
    void ChangeVolume(double delta)
    {
        SldVolume.Value = Math.Clamp(SldVolume.Value + delta, 0, 150);
    }

    void ToggleMute()
    {
        _player?.ToggleMute();
        UpdateMuteButton();
        FlashOsd(_player?.Muted == true ? "Muted" : "Unmuted");
    }

    void UpdateMuteButton()
    {
        BtnMute.Content = _player?.Muted == true ? "🔇" : "🔊";
    }

    void ToggleSubs()
    {
        if (_player == null) return;
        _player.ToggleSubs();
        FlashOsd(_player.SubsVisible ? "Subtitles on" : "Subtitles off");
    }

    // ── control bar events ───────────────────────────────────────────────────
    void BtnToggleSidebar_Click(object s, RoutedEventArgs e) => ToggleSidebar();
    void BtnMini_Click(object s, RoutedEventArgs e)          => ToggleMini();
    void BtnFullscreen_Click(object s, RoutedEventArgs e)    => ToggleFullscreen();
    void BtnPrev_Click(object s, RoutedEventArgs e)          => StepChannel(-1);
    void BtnNext_Click(object s, RoutedEventArgs e)          => StepChannel(+1);
    void BtnMute_Click(object s, RoutedEventArgs e)          => ToggleMute();
    void BtnCC_Click(object s, RoutedEventArgs e)            => ToggleSubs();

    void BtnPlayPause_Click(object s, RoutedEventArgs e)
    {
        _player?.TogglePause();
        BtnPlayPause.Content = _player?.Paused == true ? "▶" : "⏸";
    }

    void SldVolume_ValueChanged(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        int pct = (int)e.NewValue;
        if (TxtVol != null) TxtVol.Text = $"{pct}%";
        _volTimer.Stop();
        _volTimer.Start();
    }

    // ── channel list events ───────────────────────────────────────────────────
    void LstChannels_SelectionChanged(object s, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // selection-only; double-click plays
    }

    void LstChannels_DoubleClick(object s, MouseButtonEventArgs e)
    {
        if (LstChannels.SelectedItem is ChannelViewModel vm)
            PlayChannel(vm.Index);
    }

    // ── search ───────────────────────────────────────────────────────────────
    void TxtSearch_GotFocus(object s, RoutedEventArgs e)
    {
        if (_searchPh_active)
        {
            _searchPh_active = false;
            TxtSearch.Text   = "";
            TxtSearch.Foreground = (System.Windows.Media.Brush)Application.Current.Resources["BrText"];
        }
    }

    void TxtSearch_LostFocus(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtSearch.Text))
        {
            _searchPh_active = true;
            TxtSearch.Text   = _searchPh;
            TxtSearch.Foreground = (System.Windows.Media.Brush)Application.Current.Resources["BrMuted"];
            RebuildList();
        }
    }

    void TxtSearch_TextChanged(object s, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_searchPh_active) RebuildList();
    }

    // ── group filter ──────────────────────────────────────────────────────────
    void CboGroup_SelectionChanged(object s, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        _curGroup = CboGroup.SelectedItem as string ?? "All channels";
        RebuildList();
    }

    void ChkHideDead_Changed(object s, RoutedEventArgs e)
    {
        _hideDead = ChkHideDead.IsChecked == true;
        RebuildList();
    }

    // ── helpers ───────────────────────────────────────────────────────────────
    static string? GetDefaultPlaylist()
    {
        var p = App.DefaultPlaylist;
        return File.Exists(p) ? p : null;
    }
}
