using System.Globalization;

namespace ExplorerPanel;

/// <summary>
/// Тексты панели на языке интерфейса Windows: русский на русской системе, английский на всех остальных.
/// Имена папок и окна копирования Windows переводит сама.
/// </summary>
public static class Texts
{
    // Переменная окружения — чтобы проверить другой язык, не меняя язык Windows.
    private static readonly bool Russian = (Environment.GetEnvironmentVariable("EXPLORER_PANEL_LANG")
        ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName).StartsWith("ru", StringComparison.OrdinalIgnoreCase);

    private static string T(string en, string ru) => Russian ? ru : en;
    private static string Q(string name) => T($"“{name}”", $"«{name}»");

    // Окно
    public static string Title => T("Folders", "Папки");
    public static string HeaderTip => T("Drag to the other edge or to another screen", "Перетащите к другому краю или на другой экран");
    public static string SettingsTip => T("Settings", "Настройки");
    public static string HideTip => T("Hide (bring it back with the icon near the clock)", "Спрятать (вернуть — значок у часов)");
    public static string FindFolder => T("Find a folder", "Найти папку");
    public static string Clear => T("Clear", "Очистить");
    public static string Favorites => T("Favorites", "Избранное");
    public static string FavoritesHint => T("Drag a folder here to pin it", "Перетащите сюда папку, чтобы закрепить");
    public static string FullHeightTip => T("Double-click for full height", "Двойной щелчок — на всю высоту");
    public static string DockLeft => T("Dock on the left", "Прикрепить слева");
    public static string DockRight => T("Dock on the right", "Прикрепить справа");

    // Меню
    public static string Open => T("Open", "Открыть");
    public static string Pin => T("Pin to favorites", "Закрепить в избранном");
    public static string Unpin => T("Remove from favorites", "Убрать из избранного");
    public static string Reveal => T("Show in tree", "Показать в дереве");
    public static string CopyPath => T("Copy path", "Копировать путь");
    public static string Left => T("Left", "Слева");
    public static string Right => T("Right", "Справа");
    public static string ShowFiles => T("Show files", "Показывать файлы");
    public static string ShowHidden => T("Show hidden items", "Показывать скрытое");
    public static string AutoStart => T("Start with Windows", "Запускать вместе с Windows");
    public static string Exit => T("Exit", "Выход");

    // Дерево, поиск, открытие
    public static string Loading => T("Loading…", "Загрузка…");
    public static string MoreFiles(int n) => T($"… and more files: {n}", $"… и ещё файлов: {n}");
    public static string Searching => T("Searching…", "Ищу…");
    public static string NothingFound => T("Nothing found.", "Ничего не найдено.");
    public static string FirstShown(int n) => T($"Showing the first {n}. Try a more specific name.", $"Показаны первые {n}. Уточните название.");
    public static string Found(int n) => T($"Found: {n}", $"Найдено: {n}");
    public static string Missing => T("This file or folder no longer exists or is unavailable.", "Этого файла или папки больше нет, либо они недоступны.");
    public static string OpenFailed(string why) => T("Could not open: ", "Не удалось открыть: ") + why;
    public static string ClipboardBusy => T("The clipboard is in use by another program.", "Буфер обмена занят другой программой.");

    // Перетаскивание
    public static string MoveHere => T("Reorder here", "Переставить здесь");
    public static string KeysHint => T("Shift to move, Ctrl to copy", "Shift — переместить, Ctrl — копировать");
    public static string OpenItem(string name) => T("Open ", "Открыть ") + Q(name);
    public static string CopyOnly => T("This folder can only be copied (Ctrl)", "Эту папку можно только копировать (Ctrl)");
    public static string MoveItem(string name) => T("Move ", "Переместить ") + Q(name);
    public static string CopyItem(string name) => T("Copy ", "Копировать ") + Q(name);
    public static string PointAtFolder => T("Point at a folder", "Наведите на папку");
    public static string SourceCopyOnly => T("Items from here can only be copied (Ctrl)", "Отсюда можно только копировать (Ctrl)");
    public static string SourceNoCopy => T("Items from here cannot be copied", "Отсюда нельзя копировать");
    public static string MoveTo(string name) => T("Move to ", "Переместить в ") + Q(name);
    public static string CopyTo(string name) => T("Copy to ", "Копировать в ") + Q(name);
    public static string Moved(string name, int n) => T("Moved to ", "Перемещено в ") + $"{Q(name)}: {n}";
    public static string Copied(string name, int n) => T("Copied to ", "Скопировано в ") + $"{Q(name)}: {n}";
    public static string Cancelled => T("Cancelled. Some files may not have reached the folder.", "Отменено. Часть файлов могла не попасть в папку.");
    public static string MoveFailed(string name) => T("Could not move to ", "Не удалось переместить в ") + Q(name) + ".";
    public static string CopyFailed(string name) => T("Could not copy to ", "Не удалось скопировать в ") + Q(name) + ".";
    public static string IntoItself => T("A folder cannot be placed inside itself", "Нельзя поместить папку в саму себя");
    public static string AlreadyHere => T("Already in this folder", "Уже в этой папке");
}
