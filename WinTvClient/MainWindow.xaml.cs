using System.IO;
using System.Windows;
using Microsoft.Win32;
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
    List<ChannelViewModel> _filtered = new();
    readonly Dictionary<int, int> _visibleIndexByChannelIndex = new();
    int              _curIdx    = -1;
    int              _deadChannelCount;
    DispatcherTimer _navTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    DispatcherTimer _healthFilterTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    bool             _sidebarOn = true;
    bool             _mini;
    bool             _fullscreen;
    Size             _sizeBeforeMini;
    bool             _sidebarBeforeMini;
    bool             _sidebarBeforeFull;
    DispatcherTimer  _osdTimer  = new() { Interval = TimeSpan.FromSeconds(3) };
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

        LstChannels.ItemsSource = _filtered;
        ChkHideDead.IsChecked   = _state.HideDead;
        _hideDead               = _state.HideDead;
        SldVolume.Value         = _state.Volume;

        _osdTimer.Tick += (_, _) => { Osd.Visibility = Visibility.Collapsed; _osdTimer.Stop(); };
        _navTimer.Tick += (_, _) => { _navTimer.Stop(); if (_fullscreen) HideNavSidebar(); };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); RebuildList(); };
        _healthFilterTimer.Tick += (_, _) => { _healthFilterTimer.Stop(); RebuildList(); };

        _health.StatusChanged += OnHealthStatusChanged;

        // Direct keyboard handler from the native HwndHost — zero latency, no message queue
        MpvHost.KeyDown += HandleKey;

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
        else
            ShowNoPlaylist();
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
        _searchTimer.Stop();
        _healthFilterTimer.Stop();
    }

    // ── open playlist ────────────────────────────────────────────────────────
    void ShowNoPlaylist()
    {
        PlaceholderText.Text        = "No playlist loaded";
        BtnOpenPlaylist.Visibility  = Visibility.Visible;
        Placeholder.Visibility      = Visibility.Visible;
    }

    async void OpenPlaylist()
    {
        var dlg = new OpenFileDialog
        {
            Title  = "Open playlist",
            Filter = "Playlist files (*.m3u;*.m3u8)|*.m3u;*.m3u8|All files (*.*)|*.*",
        };
        if (_state.LastSource != null && !_state.LastSource.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            dlg.InitialDirectory = Path.GetDirectoryName(_state.LastSource);

        if (dlg.ShowDialog(this) == true)
            await LoadPlaylistAsync(dlg.FileName);
    }

    void BtnOpen_Click(object s, RoutedEventArgs e) => OpenPlaylist();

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

        BtnOpenPlaylist.Visibility = Visibility.Collapsed;
        PlaceholderText.Text       = "Select a channel to play";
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
        _deadChannelCount = 0;
    }

    void RebuildList()
    {
        _searchTimer.Stop();
        _healthFilterTimer.Stop();
        var query = _searchPh_active ? "" :
                    TxtSearch.Text.Trim().ToLowerInvariant();

        var filtered = new List<ChannelViewModel>(_all.Count);
        _visibleIndexByChannelIndex.Clear();
        foreach (var vm in _all)
        {
            if (_hideDead && vm.Status == StreamStatus.Dead) continue;
            if (_curGroup != "All channels" && vm.Group != _curGroup) continue;
            if (!string.IsNullOrEmpty(query) &&
                !vm.Name!.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            _visibleIndexByChannelIndex.Add(vm.Index, filtered.Count);
            filtered.Add(vm);
        }

        _filtered = filtered;
        LstChannels.ItemsSource = _filtered;

        // Re-select current
        if (_visibleIndexByChannelIndex.TryGetValue(_curIdx, out var visibleIndex))
        {
            LstChannels.SelectedIndex = visibleIndex;
            LstChannels.ScrollIntoView(_filtered[visibleIndex]);
        }
        else LstChannels.SelectedIndex = -1;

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
        TxtChannelCount.Text = $"· {_all.Count} channels, {_deadChannelCount} dead";
    }

    // ── playback ─────────────────────────────────────────────────────────────
    void PlayChannel(int index)
    {
        var player = _player;
        if (player == null || index < 0 || index >= _channels.Count) return;
        _curIdx = index;
        var ch = _channels[index];
        FlashOsd(ch.Name);
        SelectInList(_all[index]);
        Placeholder.Visibility = Visibility.Collapsed;
        player.Play(ch);
    }

    // Move selection without playing — Enter/Return or double-click confirms.
    void StepChannel(int delta)
    {
        if (_filtered.Count == 0) return;

        var currentVisibleIndex = LstChannels.SelectedIndex;
        if (currentVisibleIndex < 0 &&
            !_visibleIndexByChannelIndex.TryGetValue(_curIdx, out currentVisibleIndex))
            currentVisibleIndex = delta > 0 ? -1 : _filtered.Count;

        var nextVisibleIndex = Math.Clamp(currentVisibleIndex + delta, 0, _filtered.Count - 1);
        if (nextVisibleIndex == currentVisibleIndex) return;

        var next = _filtered[nextVisibleIndex];
        _curIdx = next.Index;
        SelectInList(next);
        FlashOsd(next.Name ?? next.Channel.Name);
        if (_fullscreen) ShowNavSidebar();
    }

    void SelectInList(ChannelViewModel channel)
    {
        if (!_visibleIndexByChannelIndex.TryGetValue(channel.Index, out var visibleIndex))
            return;

        LstChannels.SelectedIndex = visibleIndex;
        LstChannels.ScrollIntoView(channel);
    }

    // Fullscreen nav sidebar — appears on Up/Down, auto-hides after 3 s
    void ShowNavSidebar()
    {
        ColSidebar.Width      = new GridLength(SIDEBAR_W);
        ColSep.Width          = new GridLength(5);
        SidebarSep.Visibility = Visibility.Visible;
        _navTimer.Stop();
        _navTimer.Start();
    }

    void HideNavSidebar()
    {
        ColSidebar.Width      = new GridLength(0);
        ColSep.Width          = new GridLength(0);
        SidebarSep.Visibility = Visibility.Collapsed;
    }

    // ── health ───────────────────────────────────────────────────────────────
    void OnHealthStatusChanged(int index, StreamStatus status)
    {
        Dispatcher.InvokeAsync(() =>
        {
            // A probe from a replaced playlist may complete after the new list is loaded.
            if (index < 0 || index >= _all.Count) return;

            var vm = _all[index];
            var wasDead = vm.Status == StreamStatus.Dead;
            vm.Status = status;

            if (wasDead != (status == StreamStatus.Dead))
                _deadChannelCount += status == StreamStatus.Dead ? 1 : -1;

            if (_hideDead && wasDead != (status == StreamStatus.Dead) &&
                !_healthFilterTimer.IsEnabled)
                _healthFilterTimer.Start();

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
    // WPF path — only active when WPF owns keyboard focus.
    // When the native HwndHost has Win32 focus, MpvHost.KeyDown already called
    // HandleKey directly; suppressing here prevents the double-fire caused by
    // ComponentDispatcher.ThreadPreprocessMessage running before WndProc.
    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (MpvHost.HasFocus) { e.Handled = true; return; }
        if (TxtSearch.IsFocused && e.Key != Key.Escape) return;
        HandleKey(e.Key);
        e.Handled = e.Key is Key.Up or Key.Down or Key.Left or Key.Right
                                   or Key.Enter or Key.Space or Key.Tab;
    }

    // Native HwndHost path — called directly from WndProc on the UI thread,
    // no message queue round-trip so response is instantaneous
    void HandleKey(Key key)
    {
        if (key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OpenPlaylist(); return;
        }

        switch (key)
        {
            case Key.Up:     StepChannel(-1);  break;
            case Key.Down:   StepChannel(+1);  break;
            case Key.Enter:  PlayChannel(_curIdx); break;
            case Key.Space:  _player?.TogglePause(); break;
            case Key.P:      ToggleMini();     break;
            case Key.F:
            case Key.F11:    ToggleFullscreen(); break;
            case Key.Tab:    ToggleSidebar();  break;
            case Key.M:      ToggleMute();     break;
            case Key.S:      ToggleSubs();     break;
            case Key.Left:   ChangeVolume(-5); break;
            case Key.Right:  ChangeVolume(+5); break;
            case Key.Escape when _searchPh_active is false:
                TxtSearch.Text = _searchPh; _searchPh_active = true; RebuildList(); break;
            case Key.Escape when _fullscreen:
                ToggleFullscreen(); break;
            case Key.Escape when _mini:
                ToggleMini(); break;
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
        ColSidebar.Width      = show ? new GridLength(SIDEBAR_W) : new GridLength(0);
        SidebarSep.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) LstChannels.Focus();
    }

    // Save sidebar width when user drags the splitter
    void SidebarSep_DragCompleted(object s, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (ColSidebar.ActualWidth > 10)
            _sidebarOn = true;
    }

    // ── mini / popout ─────────────────────────────────────────────────────────
    void ToggleMini() => SetMini(!_mini);

    void SetMini(bool mini)
    {
        _mini = mini;
        if (mini)
        {
            if (_fullscreen) SetFullscreen(false);
            _sizeBeforeMini    = new Size(Width, Height);
            _sidebarBeforeMini = _sidebarOn;
            Header.Visibility  = Visibility.Collapsed;
            RowHeader.Height   = new GridLength(0);
            CtrlBar.Visibility = Visibility.Collapsed;
            SetSidebar(false);
            ColSep.Width = new GridLength(0);
            Width    = MINI_W;
            Height   = MINI_H;
            Topmost  = true;
        }
        else
        {
            Header.Visibility  = Visibility.Visible;
            RowHeader.Height   = new GridLength(36);
            CtrlBar.Visibility = Visibility.Visible;
            ColSep.Width = new GridLength(5);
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
            CtrlBar.Visibility = Visibility.Collapsed;
            SetSidebar(false);
            ColSep.Width = new GridLength(0);   // close the 5px gap
            WindowStyle  = WindowStyle.None;
            WindowState  = WindowState.Maximized;
        }
        else
        {
            WindowState  = WindowState.Normal;
            WindowStyle  = WindowStyle.SingleBorderWindow;
            Header.Visibility = Visibility.Visible;
            RowHeader.Height  = new GridLength(36);
            CtrlBar.Visibility = Visibility.Visible;
            ColSep.Width = new GridLength(5);
            if (_sidebarBeforeFull) SetSidebar(true);
        }
    }

    // ── volume / mute / subs ─────────────────────────────────────────────────
    void ChangeVolume(double delta)
    {
        SldVolume.Value = Math.Clamp(SldVolume.Value + delta, 0, 100);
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
        if (_player != null) _player.Volume = pct;
    }

    // ── channel list events ───────────────────────────────────────────────────
    void LstChannels_SelectionChanged(object s, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (LstChannels.SelectedItem is ChannelViewModel channel)
            _curIdx = channel.Index;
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
        if (_searchPh_active) return;
        _searchTimer.Stop();
        _searchTimer.Start();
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
