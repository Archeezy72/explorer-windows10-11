using System.Windows.Media;

namespace ExplorerPanel;

public sealed record SearchHit(string Path, string Name, string Parent, ImageSource? Icon);

internal static class FolderSearch
{
    public const int Limit = 200;

    /// <summary>Ищет в ширину сразу по личным папкам и дискам: верхние уровни находятся раньше глубоко вложенных.</summary>
    public static void Run(string query, Action<SearchHit> found, CancellationToken token)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Десятки тысяч служебных папок, которые забили бы собой результаты.
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };
        int count = 0;
        var roots = Shell.KnownFolders()
            .Append(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
            .Concat(DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
                .Select(d => d.Name));

        var queue = new Queue<string>(roots);
        while (queue.TryDequeue(out var dir))
        {
            if (!seen.Add(dir)) continue;
            try
            {
                foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("*", FolderNode.Options))
                {
                    if (token.IsCancellationRequested) return;
                    if (seen.Contains(d.FullName)) continue;
                    if (d.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                    {
                        found(new SearchHit(d.FullName, d.Name, dir, Shell.FolderIcon));
                        if (++count >= Limit) return;
                    }
                    // По ссылкам не ходим, иначе можно зациклиться.
                    if ((d.Attributes & FileAttributes.ReparsePoint) == 0) queue.Enqueue(d.FullName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
