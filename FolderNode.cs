using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace ExplorerPanel;

public sealed class FolderNode : INotifyPropertyChanged
{
    private record Entry(string Path, string Name, ImageSource? Icon, bool HasChildren);

    /// <summary>Больше строк в одной папке заметно тормозят дерево.</summary>
    private const int MaxFiles = 1000;

    public static bool ShowHidden, ShowFiles;
    public static event Action? ExpansionChanged;

    private bool _expanded, _selected;
    private Task _loading = Task.CompletedTask;
    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _refresh;

    private FolderNode(Entry e)
    {
        (Path, Name, Icon) = (e.Path, e.Name, e.Icon);
        SetHasChildren(e.HasChildren);
    }

    public string Path { get; }
    public string Name { get; }
    public ImageSource? Icon { get; }
    public ObservableCollection<FolderNode> Children { get; } = [];
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
            if (value) { Watch(); _loading = LoadAsync(); }
            else StopWatching();
            ExpansionChanged?.Invoke();
        }
    }

    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
        }
    }

    public static async Task<List<FolderNode>> LoadRootsAsync()
    {
        var entries = await Task.Run(() =>
        {
            var list = Shell.KnownFolders().Select(p => MakeEntry(p, Shell.GetDisplayName(p), true)).ToList();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.IsReady) list.Add(MakeEntry(d.Name, Shell.GetDisplayName(d.Name), true));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return list;
        });
        return entries.Select(e => new FolderNode(e)).ToList();
    }

    /// <summary>Папка сама по себе, без родителя. Может временно не существовать, например на вынутой флешке.</summary>
    public static async Task<FolderNode> LoadSingleAsync(string path) =>
        new(await Task.Run(() => File.Exists(path)
            ? new Entry(path, NameOf(path), Shell.GetFileIcon(path), false)
            : MakeEntry(path, Directory.Exists(path) ? Shell.GetDisplayName(path) : NameOf(path), true)));

    public static string NameOf(string path) => System.IO.Path.GetFileName(path) is { Length: > 0 } n ? n : path;

    /// <summary>Раскрывает папку и ждёт, пока появятся её подпапки.</summary>
    public Task ExpandAsync()
    {
        IsExpanded = true;
        return _loading;
    }

    /// <summary>Раскрывает ветку так, как она была раскрыта раньше.</summary>
    public async Task RestoreAsync(IReadOnlySet<string> expanded, string root)
    {
        if (!expanded.Contains(Key(root))) return;
        await ExpandAsync();
        await Task.WhenAll(Children.ToList().Select(c => c.RestoreAsync(expanded, root)));
    }

    /// <summary>Раскрытые папки ветки, до первой свёрнутой.</summary>
    public IEnumerable<string> ExpandedKeys(string root) =>
        _expanded ? Children.SelectMany(c => c.ExpandedKeys(root)).Prepend(Key(root)) : [];

    private string Key(string root) => root + "|" + Path;

    /// <summary>Перечитывает подпапки, сохраняя уже раскрытые ветки.</summary>
    public async Task LoadAsync()
    {
        var entries = await Task.Run(() => ReadChildren(Path));
        var old = Children.Where(c => c.Path != "").ToDictionary(c => c.Path);
        var wanted = entries.Select(e => old.TryGetValue(e.Path, out var n) ? n.Update(e) : new FolderNode(e)).ToList();

        var keep = wanted.ToHashSet();
        for (int i = Children.Count - 1; i >= 0; i--)
            if (!keep.Contains(Children[i])) { Children[i].Dispose(); Children.RemoveAt(i); }
        for (int i = 0; i < wanted.Count; i++)
        {
            if (i < Children.Count && Children[i] == wanted[i]) continue;
            int at = Children.IndexOf(wanted[i]);
            if (at >= 0) Children.Move(at, i);
            else Children.Insert(i, wanted[i]);
        }
    }

    public void Dispose()
    {
        StopWatching();
        foreach (var c in Children) c.Dispose();
    }

    private FolderNode Update(Entry e)
    {
        if (!_expanded) SetHasChildren(e.HasChildren);
        return this;
    }

    // Пустышка внутри нужна, чтобы у папки появилась стрелка до загрузки содержимого.
    private void SetHasChildren(bool has)
    {
        if (!has) Children.Clear();
        else if (Children.Count == 0) Children.Add(new FolderNode(new Entry("", Texts.Loading, null, false)));
    }

    private void Watch()
    {
        try
        {
            // Слежение за флешкой не дало бы её безопасно извлечь.
            if (new DriveInfo(Path).DriveType != DriveType.Fixed) return;
            _refresh ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background,
                (_, _) => { _refresh!.Stop(); if (_expanded) _ = LoadAsync(); }, Application.Current.Dispatcher);
            _refresh.Stop();
            _watcher = new FileSystemWatcher(Path) { NotifyFilter = NotifyFilters.DirectoryName | (ShowFiles ? NotifyFilters.FileName : 0) };
            _watcher.Created += Changed;
            _watcher.Deleted += Changed;
            _watcher.Renamed += Changed;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { StopWatching(); }
    }

    private void Changed(object sender, FileSystemEventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() => { _refresh?.Stop(); _refresh?.Start(); });

    private void StopWatching()
    {
        _refresh?.Stop();
        _watcher?.Dispose();
        _watcher = null;
    }

    public static EnumerationOptions Options => new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = ShowHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
    };

    private static List<Entry> ReadChildren(string path)
    {
        var list = new List<Entry>();
        try
        {
            foreach (var d in new DirectoryInfo(path).EnumerateDirectories("*", Options))
            {
                // ReadOnly/System у папки означает «особый вид»: своё имя или значок из desktop.ini.
                bool special = (d.Attributes & (FileAttributes.ReadOnly | FileAttributes.System)) != 0;
                list.Add(MakeEntry(d.FullName, special ? Shell.GetDisplayName(d.FullName) : d.Name, special));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        list.Sort((a, b) => Native.StrCmpLogicalW(a.Name, b.Name));
        if (ShowFiles) AddFiles(path, list);
        return list;
    }

    private static void AddFiles(string path, List<Entry> list)
    {
        try
        {
            var files = Directory.EnumerateFiles(path, "*", Options).ToList();
            files.Sort((a, b) => Native.StrCmpLogicalW(NameOf(a), NameOf(b)));
            list.AddRange(files.Take(MaxFiles).Select(f => new Entry(f, NameOf(f), Shell.GetFileIcon(f), false)));
            if (files.Count > MaxFiles) list.Add(new Entry("", Texts.MoreFiles(files.Count - MaxFiles), null, false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static Entry MakeEntry(string path, string name, bool ownIcon)
    {
        bool has = false;
        try { has = (ShowFiles
            ? Directory.EnumerateFileSystemEntries(path, "*", Options)
            : Directory.EnumerateDirectories(path, "*", Options)).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new Entry(path, name, (ownIcon ? Shell.GetIcon(path) : null) ?? Shell.FolderIcon, has);
    }
}
