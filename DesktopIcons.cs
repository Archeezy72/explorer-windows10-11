using System.Text.Json;
using static ExplorerPanel.Native;

namespace ExplorerPanel;

/// <summary>
/// Возвращает значки рабочего стола на места. Проводник хранит отдельную раскладку для каждого размера
/// рабочей области, поэтому при закреплении панели он перемешивает весь стол.
/// </summary>
internal sealed class DesktopIcons(string file)
{
    private sealed record Saved(string Screen, Dictionary<string, int[]> Moved);

    private Dictionary<string, POINT>? _original; // где значки должны быть без панели
    private Dictionary<string, POINT>? _placed;   // куда мы их поставили при закреплённой панели
    private Dictionary<string, POINT> _moved = new(StringComparer.OrdinalIgnoreCase); // что человек передвинул сам

    /// <summary>Вызывать до изменения рабочей области.</summary>
    public async Task Before()
    {
        var now = await Task.Run(DesktopView.Read);
        // Сразу после входа в Windows рабочий стол может быть ещё не готов.
        for (int i = 0; now == null && _original == null && i < 10; i++)
        {
            await Task.Delay(500);
            now = await Task.Run(DesktopView.Read);
        }
        Remember(now);
    }

    /// <summary>Запоминает то, что передвинули при открытой панели. Для выключения компьютера, когда ждать нельзя.</summary>
    public void Remember() => Remember(DesktopView.Read());

    private void Remember(Dictionary<string, POINT>? now)
    {
        if (now is not { Count: > 0 }) return;
        if (_original == null)
        {
            _original = now;
            _moved = Load();
            foreach (var (name, p) in _moved) if (now.ContainsKey(name)) _original[name] = p;
            return;
        }
        if (_placed == null) return;
        bool changed = false;
        foreach (var (name, p) in now)
        {
            // Проводник позже сам подравнивает значки по сетке на несколько точек, это не перестановка.
            if (_placed.TryGetValue(name, out var was) && Math.Abs(was.X - p.X) < 50 && Math.Abs(was.Y - p.Y) < 50) continue;
            _original[name] = _moved[name] = p;
            changed = true;
        }
        if (!changed) return;
        _placed = now;
        Save();
    }

    /// <summary>Вызывать после изменения рабочей области; strip — полоса панели или null, если панель убрана.</summary>
    public async Task After(RECT? strip)
    {
        if (_original == null) return;
        await Settle();
        var target = strip is { } s ? await Task.Run(() => Fit(_original, s)) : _original;
        for (int i = 0; i < 2; i++)
        {
            await Task.Run(() => DesktopView.Write(target));
            await Task.Delay(300); // проводник может переставить значки ещё раз, вдогонку
        }
        _placed = await Task.Run(DesktopView.Read);
        if (strip != null) return;
        Forget();
        try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Сменились мониторы: прежние координаты больше ничего не значат.</summary>
    public void Forget()
    {
        _original = _placed = null;
        _moved = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Ждёт, пока проводник закончит собственную перестановку.</summary>
    public static async Task Settle()
    {
        await Task.Delay(400);
        var last = await Task.Run(DesktopView.Read);
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(150);
            var now = await Task.Run(DesktopView.Read);
            if (last != null && now != null && now.Count == last.Count
                && now.All(n => last.TryGetValue(n.Key, out var p) && Same(p, n.Value))) return;
            last = now;
        }
    }

    /// <summary>Ждёт появления панели задач и значков, но не дольше полуминуты.</summary>
    public static async Task Ready()
    {
        int last = -1;
        for (int i = 0; i < 60; i++)
        {
            // Пустой стол тоже бывает, поэтому важно лишь, что число значков перестало меняться.
            int count = FindWindow("Shell_TrayWnd", null) == IntPtr.Zero ? -1 : (await Task.Run(DesktopView.Read))?.Count ?? -1;
            if (count >= 0 && count == last) return;
            last = count;
            await Task.Delay(500);
        }
    }

    /// <summary>Значки из-под панели переезжают в ближайшее свободное место, остальные стоят где стояли.</summary>
    private static Dictionary<string, POINT> Fit(Dictionary<string, POINT> original, RECT strip)
    {
        var cell = DesktopView.Spacing();
        int ox = GetSystemMetrics(76), oy = GetSystemMetrics(77); // координаты стола отсчитываются от угла всех экранов
        var result = new Dictionary<string, POINT>(StringComparer.OrdinalIgnoreCase);
        var homeless = new List<KeyValuePair<string, POINT>>();
        foreach (var icon in original)
        {
            int x = icon.Value.X + ox;
            bool covered = x + cell.X > strip.Left && x < strip.Right && icon.Value.Y + oy < strip.Bottom && icon.Value.Y + oy >= strip.Top;
            if (covered) homeless.Add(icon);
            else result[icon.Key] = icon.Value;
        }
        if (homeless.Count == 0) return result;

        var work = MonitorAt(new POINT { X = (strip.Left + strip.Right) / 2, Y = (strip.Top + strip.Bottom) / 2 }).rcWork;
        int startX = Phase(original.Values.Select(p => p.X + ox - work.Left), cell.X);
        int startY = Phase(original.Values.Select(p => p.Y + oy - work.Top), cell.Y);
        var free = new List<POINT>();
        for (int x = work.Left + startX; x + cell.X <= work.Right; x += cell.X)
            for (int y = work.Top + startY; y + cell.Y <= work.Bottom; y += cell.Y)
                free.Add(new POINT { X = x - ox, Y = y - oy });
        free.RemoveAll(f => result.Values.Any(p => Math.Abs(p.X - f.X) < cell.X * 0.7 && Math.Abs(p.Y - f.Y) < cell.Y * 0.7));

        foreach (var (name, p) in homeless)
        {
            if (free.Count == 0) break;
            var best = free.MinBy(f => Math.Pow(f.X - p.X, 2) + Math.Pow(f.Y - p.Y, 2));
            free.Remove(best);
            result[name] = best;
        }
        return result;

        static int Phase(IEnumerable<int> values, int step) =>
            values.Select(v => (v % step + step) % step).GroupBy(v => v).MaxBy(g => g.Count())?.Key ?? 0;
    }

    private static bool Same(POINT a, POINT b) => a.X == b.X && a.Y == b.Y;

    private Dictionary<string, POINT> Load()
    {
        var result = new Dictionary<string, POINT>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is { } saved && saved.Screen == ScreenLayout())
                foreach (var (name, p) in saved.Moved) result[name] = new POINT { X = p[0], Y = p[1] };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return result;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(
                new Saved(ScreenLayout(), _moved.ToDictionary(m => m.Key, m => new[] { m.Value.X, m.Value.Y }))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
