using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using static ExplorerPanel.Native;
using Forms = System.Windows.Forms;

namespace ExplorerPanel;

public partial class MainWindow : Window
{
    private const double MinPanelWidth = 160, MinPanelHeight = 200;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private readonly Settings _settings = Settings.Load();
    private readonly Forms.NotifyIcon _tray = new();
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _drivesDelay = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _expansionDelay = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _restoring;
    private ObservableCollection<FolderNode> _roots = [];
    private readonly ObservableCollection<FolderNode> _favorites = [];
    /// <summary>Список, с которым работали последним: к нему относятся меню и Enter.</summary>
    private ItemsControl? _activeList;
    private CancellationTokenSource? _search;
    private IntPtr _hWnd;
    private AppBar _bar = null!;
    private RECT _strip;
    private readonly DesktopIcons _icons = new(Settings.IconsPath);
    private string _screens = ScreenLayout();
    private (RECT Monitor, bool Left, int Width) _reserved;
    private bool _shown = true, _docking, _dockAgain; // _shown — панель должна быть на экране
    private bool _resizing, _scrolling, _closing, _canClose;

    // Перетаскивание: либо папка (_dragPath), либо сама панель (_dragPanel).
    private string? _dragPath;
    private ImageSource? _dragIcon;
    private bool _dragPanel;
    private POINT _dragStart;
    private GhostWindow? _ghost;

    public MainWindow()
    {
        InitializeComponent();
        FolderNode.ShowHidden = _settings.ShowHidden;
        FolderNode.ShowFiles = _settings.ShowFiles;
        ApplyTheme();
        InitFileDrop();
        Favorites.ItemsSource = _favorites;
        SizeChanged += (_, _) => Favorites.MaxHeight = ActualHeight * 0.4;
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); StartSearch(); };
        _drivesDelay.Tick += async (_, _) => { _drivesDelay.Stop(); await RefreshRoots(); await RefreshFavorites(true); };
        // Пишем не только при выходе: при выключении компьютера программу могут закрыть без предупреждения.
        _expansionDelay.Tick += (_, _) => SaveExpansion();
        FolderNode.ExpansionChanged += () => { _expansionDelay.Stop(); _expansionDelay.Start(); };
        SystemEvents.UserPreferenceChanged += OnPreferences;

        _tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        _tray.Text = Texts.Title;
        _tray.Visible = true;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) { if (_shown) HidePanel(); else ShowPanel(); }
            else { Activate(); OpenSettings(PlacementMode.MousePoint, null); }
        };
    }

    // ---------- Место на экране ----------

    protected override async void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hWnd = new WindowInteropHelper(this).Handle;
        AddExStyle(_hWnd, 0x80); // не показывать в Alt+Tab
        _bar = new AppBar(_hWnd);
        HwndSource.FromHwnd(_hWnd)!.AddHook(WndProc);
        Shell.LargeIcons = ScaleOf(FindMonitor(_settings.Monitor)) > 1;
        Dock();
        await RefreshFavorites();
        await RefreshRoots();
    }

    /// <summary>Приводит экран к нужному виду. Вызовы во время работы сливаются в один повтор.</summary>
    private async void Dock() => await DockAsync();

    private async Task DockAsync()
    {
        _dockAgain = true;
        if (_docking) return;
        _docking = true;
        try
        {
            while (_dockAgain)
            {
                _dockAgain = false;
                await DockOnce();
            }
        }
        finally { _docking = false; }
    }

    private async Task DockOnce()
    {
        if (ScreenLayout() is var screens && screens != _screens)
        {
            // Новый набор мониторов: даём проводнику разложить стол по-своему и берём это за исходное.
            _screens = screens;
            _bar.Release();
            _icons.Forget();
            await DesktopIcons.Settle();
        }
        if (!_shown)
        {
            if (!_bar.IsReserved) return;
            await _icons.Before();
            _bar.Release();
            await _icons.After(null);
            return;
        }

        var monitor = FindMonitor(_settings.Monitor);
        double scale = ScaleOf(monitor);
        var info = InfoOf(monitor);
        var want = (info.rcMonitor, _settings.OnLeft, (int)(_settings.Width * scale));
        bool changes = !_bar.IsReserved || !want.Equals(_reserved);
        if (changes)
        {
            int left = _settings.OnLeft ? info.rcMonitor.Left : info.rcMonitor.Right - want.Item3;
            Move(left, info.rcWork.Top, want.Item3, info.rcWork.Height);
            await _icons.Before();
        }
        _strip = _bar.Reserve(info.rcMonitor, _settings.OnLeft, want.Item3);
        _reserved = want;
        int height = _settings.Height > 0 ? Math.Min((int)(_settings.Height * scale), _strip.Height) : _strip.Height;
        Move(_strip.Left, _strip.Top, _strip.Width, height);

        WidthGrip.HorizontalAlignment = _settings.OnLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Edge.BorderThickness = new Thickness(_settings.OnLeft ? 0 : 1, 0, _settings.OnLeft ? 1 : 0, height < _strip.Height ? 1 : 0);
        if (changes) await _icons.After(_strip);
    }

    private void Move(int x, int y, int w, int h) =>
        SetWindowPos(_hWnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);

    private void DockLater() => Dispatcher.BeginInvoke(() => { if (_shown && !_resizing) Dock(); });

    private IntPtr WndProc(IntPtr hWnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if ((uint)msg == AppBar.Callback)
        {
            if (w == AppBar.PosChanged) DockLater();
            else if (w == AppBar.FullScreen) Topmost = l == IntPtr.Zero; // уступаем полноэкранному видео и играм
            handled = true;
        }
        else if ((uint)msg == TaskbarCreated) { _bar.Forget(); DockLater(); }
        else if (msg == 0x0006) _bar.NotifyActivate();
        else if (msg == 0x0047) _bar.NotifyMoved();
        else if (msg is 0x007E or 0x02E0) DockLater(); // сменилось разрешение или масштаб
        else if (msg == 0x0219) { _drivesDelay.Stop(); _drivesDelay.Start(); } // подключили или вынули диск
        return IntPtr.Zero;
    }

    private void OnWidthDrag(object sender, DragDeltaEventArgs e)
    {
        _resizing = true;
        GetCursorPos(out var p);
        GetWindowRect(_hWnd, out var r);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int max = InfoOf(FindMonitor(_settings.Monitor)).rcMonitor.Width / 2;
        int width = Math.Clamp(_settings.OnLeft ? p.X - r.Left : r.Right - p.X, (int)(MinPanelWidth * scale), max);
        Move(_settings.OnLeft ? r.Left : r.Right - width, r.Top, width, r.Height);
        _settings.Width = width / scale;
    }

    private void OnHeightDrag(object sender, DragDeltaEventArgs e)
    {
        _resizing = true;
        GetCursorPos(out var p);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        int height = Math.Clamp(p.Y - _strip.Top, Math.Min((int)(MinPanelHeight * scale), _strip.Height), _strip.Height);
        Move(_strip.Left, _strip.Top, _strip.Width, height);
        _settings.Height = height >= _strip.Height - 8 ? 0 : height / scale;
    }

    private void OnResized(object sender, DragCompletedEventArgs e)
    {
        if (!_resizing) return;
        _resizing = false;
        SaveAndDock();
    }

    private void OnFullHeight(object sender, MouseButtonEventArgs e) { _settings.Height = 0; SaveAndDock(); }

    private void SaveAndDock() { _settings.Save(); Dock(); }

    public void ShowPanel()
    {
        if (_closing) return;
        _shown = true;
        Show();
        Dock();
        Activate();
    }

    private void HidePanel() { _shown = false; Hide(); Dock(); }

    /// <summary>Windows выключается: ждать проводник некогда, только запоминаем.</summary>
    public void PrepareForShutdown()
    {
        _canClose = true;
        if (_bar.IsReserved && !_docking) _icons.Remember();
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (!_canClose)
        {
            // Сначала освобождаем место и возвращаем значки, потом закрываемся по-настоящему.
            e.Cancel = true;
            if (_closing) return;
            _closing = true;
            _tray.Visible = false;
            HidePanel();
            while (_docking) await Task.Delay(50);
            _canClose = true;
            Close();
            return;
        }
        _closing = true;
        _search?.Cancel();
        if (_expansionDelay.IsEnabled) SaveExpansion();
        SystemEvents.UserPreferenceChanged -= OnPreferences;
        _bar.Release();
        _tray.Dispose();
    }

    // ---------- Дерево ----------

    private async Task RefreshRoots()
    {
        var fresh = await FolderNode.LoadRootsAsync();
        // Уже раскрытые корни оставляем как есть, чтобы подключение флешки не сворачивало дерево.
        var old = _roots.ToDictionary(r => r.Path);
        var next = fresh.Select(n => old.Remove(n.Path, out var kept) ? kept : n).ToList();
        foreach (var gone in old.Values) gone.Dispose();
        if (next.SequenceEqual(_roots)) return;
        var added = next.Except(_roots).ToList();
        _roots = new(next);
        Tree.ItemsSource = _roots;
        await Restore(added, _settings.ExpandedTree);
    }

    private async Task Restore(List<FolderNode> nodes, List<string> saved)
    {
        var expanded = saved.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _restoring++;
        try { await Task.WhenAll(nodes.Select(n => n.RestoreAsync(expanded, n.Path))); }
        finally { _restoring--; }
    }

    private void SaveExpansion()
    {
        // Наполовину восстановленное дерево затёрло бы сохранённое: таймер попробует позже.
        if (_restoring > 0) return;
        _expansionDelay.Stop();
        _settings.ExpandedTree = Collect(_roots, _settings.ExpandedTree);
        _settings.ExpandedFavorites = Collect(_favorites, _settings.ExpandedFavorites)
            .Where(k => FavoriteIndex(k[..k.IndexOf('|')]) >= 0).ToList();
        _settings.Save();

        // Корни, которых сейчас нет (вынутая флешка), помним такими, какими они были.
        static List<string> Collect(IEnumerable<FolderNode> nodes, List<string> saved)
        {
            var present = nodes.Select(n => n.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return nodes.SelectMany(n => n.ExpandedKeys(n.Path))
                .Concat(saved.Where(k => k.Contains('|') && !present.Contains(k[..k.IndexOf('|')]))).ToList();
        }
    }

    /// <summary>Приводит блок «Избранное» в соответствие с настройками; reload перечитывает нераскрытые папки.</summary>
    private async Task RefreshFavorites(bool reload = false)
    {
        var nodes = _favorites.Where(f => !reload || f.IsExpanded).ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var path in _settings.Favorites.ToList())
            if (!nodes.ContainsKey(path)) nodes[path] = await FolderNode.LoadSingleAsync(path);

        // Пока папки читались, список могли изменить, поэтому сверяемся с ним ещё раз.
        var next = _settings.Favorites.Where(nodes.ContainsKey).Select(p => nodes[p]).ToList();
        var added = next.Except(_favorites).ToList();
        foreach (var gone in _favorites.Except(next).ToList()) gone.Dispose();
        _favorites.Clear();
        foreach (var node in next) _favorites.Add(node);
        FavoritesHint.Visibility = _settings.Favorites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        await Restore(added, _settings.ExpandedFavorites);
    }

    private int FavoriteIndex(string path) =>
        _settings.Favorites.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    private async Task Pin(string path, int index)
    {
        int old = FavoriteIndex(path);
        if (old >= 0)
        {
            _settings.Favorites.RemoveAt(old);
            if (old < index) index--;
        }
        _settings.Favorites.Insert(Math.Min(index, _settings.Favorites.Count), path);
        _settings.Save();
        await RefreshFavorites();
    }

    private async Task Unpin(string path)
    {
        if (FavoriteIndex(path) is var i and >= 0) _settings.Favorites.RemoveAt(i);
        _settings.Save();
        await RefreshFavorites();
    }

    private bool OverFavorites(POINT p)
    {
        var local = FavoritesArea.PointFromScreen(new Point(p.X, p.Y));
        return OverPanel(p) && local.Y >= 0 && local.Y < FavoritesArea.ActualHeight;
    }

    /// <summary>Куда среди избранных встанет папка и на какой высоте рисовать черту.</summary>
    private (int Index, double Y) FavoriteSlot(POINT p)
    {
        double y = Favorites.PointFromScreen(new Point(p.X, p.Y)).Y, bottom = 0;
        for (int i = 0; i < _favorites.Count; i++)
        {
            if (Favorites.ItemContainerGenerator.ContainerFromIndex(i) is not TreeViewItem item) continue;
            double top = item.TranslatePoint(default, Favorites).Y;
            if (y < top + item.ActualHeight / 2) return (i, top);
            bottom = top + item.ActualHeight;
        }
        return (_favorites.Count, bottom);
    }

    private void ShowDropLine(POINT? p)
    {
        DropLine.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        if (p is { } point)
            DropLine.Margin = new Thickness(4, Math.Clamp(FavoriteSlot(point).Y - 1, 0, Math.Max(0, Favorites.ActualHeight - 2)), 4, 0);
    }

    private async Task Reveal(string path)
    {
        Query.Text = "";
        var node = _roots.Where(r => IsInside(path, r.Path)).MaxBy(r => r.Path.Length);
        while (node != null && !Same(node.Path, path))
        {
            await node.ExpandAsync();
            node = node.Children.FirstOrDefault(c => c.Path != "" && IsInside(path, c.Path));
        }
        if (node == null) return;
        node.IsSelected = false;
        node.IsSelected = true;

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static bool IsInside(string path, string root) =>
            Same(path, root) || path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private void OnTreeSelected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TreeViewItem item) return;
        // Два дерева, но выделение на панели должно быть одно.
        if ((sender == Tree ? Favorites : Tree).SelectedItem is FolderNode other) other.IsSelected = false;
        Dispatcher.BeginInvoke(item.BringIntoView, DispatcherPriority.Loaded);
    }

    // По умолчанию WPF при выборе прокручивает дерево и вбок — от этого оно «прыгает».
    private void OnBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (_scrolling || sender is not TreeViewItem item || Ancestor<TreeView>(item) is not { } tree) return;
        e.Handled = true;
        _scrolling = true;
        try { item.BringIntoView(new Rect(tree.TranslatePoint(new Point(4, 0), item).X, 0, 1, 26)); }
        finally { _scrolling = false; }
    }

    // ---------- Перетаскивание ----------

    private static (string Path, ImageSource? Icon)? FolderOf(object? data) => data switch
    {
        FolderNode { Path: not "" } n => (n.Path, n.Icon),
        SearchHit h => (h.Path, h.Icon),
        _ => null,
    };

    private static T? Ancestor<T>(object source) where T : DependencyObject
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T t) return t;
        return null;
    }

    private static (string Path, ImageSource? Icon)? FolderUnder(object source)
    {
        if (Ancestor<ButtonBase>(source) != null || Ancestor<ScrollBar>(source) != null) return null;
        return FolderOf(((FrameworkElement?)Ancestor<TreeViewItem>(source) ?? Ancestor<ListBoxItem>(source))?.DataContext);
    }

    private void OnFolderDown(object sender, MouseButtonEventArgs e)
    {
        _activeList = (ItemsControl)sender;
        if (FolderUnder(e.OriginalSource) is not { } folder) return;
        if (e.ClickCount == 2)
        {
            _dragPath = null;
            e.Handled = true;
            Open(folder.Path, null);
            return;
        }
        (_dragPath, _dragIcon) = folder;
        GetCursorPos(out _dragStart);
    }

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        _dragPanel = true;
        GetCursorPos(out _dragStart);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_dragPath == null && !_dragPanel) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        GetCursorPos(out var p);
        if (_ghost == null)
        {
            if (Math.Abs(p.X - _dragStart.X) < 6 && Math.Abs(p.Y - _dragStart.Y) < 6) return;
            e.Handled = true;
            if (_dragPath is { } path)
            {
                var icon = _dragIcon;
                (_dragPath, _dragIcon) = (null, null);
                DragItem(path, icon);
                return;
            }
            _ghost = new GhostWindow(this, null);
            Mouse.Capture(this);
            Focus();
        }
        _ghost.Follow(p, DropSide(p).Left ? Texts.DockLeft : Texts.DockRight);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        bool dragged = _ghost != null;
        EndDrag();
        if (!dragged) return;
        e.Handled = true;
        GetCursorPos(out var p);
        (_settings.OnLeft, _settings.Monitor) = DropSide(p);
        SaveAndDock();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_ghost != null && Mouse.Captured != this) EndDrag();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && _ghost != null) { EndDrag(); e.Handled = true; }
    }

    private void EndDrag()
    {
        var ghost = _ghost;
        (_ghost, _dragPath, _dragIcon, _dragPanel) = (null, null, null, false);
        if (ghost == null) return;
        ghost.Close();
        if (Mouse.Captured == this) Mouse.Capture(null);
    }

    private bool OverPanel(POINT p) => GetWindowRect(_hWnd, out var r) && r.Contains(p);

    private static (bool Left, string Monitor) DropSide(POINT p)
    {
        var m = MonitorAt(p);
        return (p.X < (m.rcMonitor.Left + m.rcMonitor.Right) / 2, m.szDevice);
    }

    private async void Open(string path, POINT? at)
    {
        try
        {
            if (Directory.Exists(path)) await Shell.OpenFolder(path, at);
            else if (File.Exists(path)) await Shell.OpenFile(path);
            else Notice(Texts.Missing);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { } // человек сам отказался от запуска
        catch (Win32Exception ex) { Notice(Texts.OpenFailed(ex.Message)); }
    }

    // ---------- Меню и клавиши ----------

    private string? SelectedPath => FolderOf(_activeList switch
    {
        ListBox l => l.SelectedItem,
        TreeView t => t.SelectedItem,
        _ => null,
    })?.Path;

    private void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        _activeList = (ItemsControl)sender;
        if (Ancestor<TreeViewItem>(e.OriginalSource) is { } t) t.IsSelected = true;
        else if (Ancestor<ListBoxItem>(e.OriginalSource) is { } l) l.IsSelected = true;
    }

    private void OnMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _activeList = (ItemsControl)sender;
        if (SelectedPath is not { } path) { e.Handled = true; return; }
        var items = ((ContextMenu)Resources["FolderMenu"]).Items;
        ((MenuItem)items[1]).Header = FavoriteIndex(path) < 0 ? Texts.Pin : Texts.Unpin;
        ((MenuItem)items[2]).Visibility = sender == Tree ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnMenuOpen(object sender, RoutedEventArgs e) { if (SelectedPath is { } p) Open(p, null); }

    private async void OnMenuPin(object sender, RoutedEventArgs e)
    {
        if (SelectedPath is not { } p) return;
        if (FavoriteIndex(p) < 0) await Pin(p, _settings.Favorites.Count);
        else await Unpin(p);
    }

    private async void OnMenuReveal(object sender, RoutedEventArgs e) { if (SelectedPath is { } p) await Reveal(p); }

    private void OnMenuCopy(object sender, RoutedEventArgs e)
    {
        try { if (SelectedPath is { } p) Clipboard.SetText(p); }
        catch (COMException) { ShowStatus(Texts.ClipboardBusy); }
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        _activeList = (ItemsControl)sender;
        if (e.Key == Key.Enter && SelectedPath is { } p) { Open(p, null); e.Handled = true; }
    }

    private void OnHide(object sender, RoutedEventArgs e) => HidePanel();
    private void OnSettings(object sender, RoutedEventArgs e) => OpenSettings(PlacementMode.Bottom, (UIElement)sender);

    private void OpenSettings(PlacementMode placement, UIElement? target)
    {
        var menu = new ContextMenu { Placement = placement, PlacementTarget = target };
        Add(Texts.Left, _settings.OnLeft, () => { _settings.OnLeft = true; ShowPanel(); SaveAndDock(); });
        Add(Texts.Right, !_settings.OnLeft, () => { _settings.OnLeft = false; ShowPanel(); SaveAndDock(); });
        menu.Items.Add(new Separator());
        Add(Texts.ShowFiles, _settings.ShowFiles, () =>
            Rebuild(() => FolderNode.ShowFiles = _settings.ShowFiles = !_settings.ShowFiles));
        Add(Texts.ShowHidden, _settings.ShowHidden, () =>
            Rebuild(() => FolderNode.ShowHidden = _settings.ShowHidden = !_settings.ShowHidden));
        Add(Texts.AutoStart, Settings.AutoStart, () => Settings.AutoStart = !Settings.AutoStart);
        menu.Items.Add(new Separator());
        Add(Texts.Exit, false, Close);
        menu.IsOpen = true;

        void Add(string text, bool on, Action action)
        {
            var item = new MenuItem { Header = text, IsChecked = on };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private async void Rebuild(Action change)
    {
        SaveExpansion(); // папки создадутся заново и раскроются по сохранённому списку
        change();
        _settings.Save();
        foreach (var node in _roots.Concat(_favorites)) node.Dispose();
        _roots = [];
        _favorites.Clear();
        await RefreshFavorites();
        await RefreshRoots();
    }

    // ---------- Поиск ----------

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        bool any = Query.Text.Length > 0;
        Hint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        Clear.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _search?.Cancel();
        _searchDelay.Stop();
        if (Query.Text.Trim().Length >= 2) { _searchDelay.Start(); return; }
        Results.Visibility = Status.Visibility = Visibility.Collapsed;
        Tree.Visibility = Visibility.Visible;
    }

    private async void StartSearch()
    {
        var cts = _search = new CancellationTokenSource();
        var hits = new ObservableCollection<SearchHit>();
        Results.ItemsSource = hits;
        Results.Visibility = Visibility.Visible;
        Tree.Visibility = Visibility.Collapsed;
        ShowStatus(Texts.Searching);
        var query = Query.Text.Trim();
        await Task.Run(() => FolderSearch.Run(query, hit => Dispatcher.BeginInvoke(() => hits.Add(hit)), cts.Token));
        if (cts.IsCancellationRequested) return;
        ShowStatus(hits.Count == 0 ? Texts.NothingFound
            : hits.Count >= FolderSearch.Limit ? Texts.FirstShown(FolderSearch.Limit)
            : Texts.Found(hits.Count));
    }

    private void ShowStatus(string text) { _noticeEnd.Stop(); Status.Text = text; Status.Visibility = Visibility.Visible; }

    private void OnClear(object sender, RoutedEventArgs e) { Query.Text = ""; Query.Focus(); }
    private void OnQueryKey(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Query.Text = ""; }

    // ---------- Тема ----------

    private void OnPreferences(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(ApplyTheme);

    private void ApplyTheme()
    {
        bool light = Settings.LightTheme;
        Set("Bg", light ? "#F7F7F7" : "#202020");
        Set("Fg", light ? "#1B1B1B" : "#F2F2F2");
        Set("Field", light ? "#FFFFFF" : "#2B2B2B");
        Set("Line", light ? "#D9D9D9" : "#3A3A3A");
        Set("Hover", light ? "#14000000" : "#18FFFFFF");
        Set("Selected", light ? "#26000000" : "#2EFFFFFF");
        Resources["Accent"] = SystemParameters.WindowGlassBrush;

        void Set(string key, string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            Resources[key] = brush;
        }
    }
}
