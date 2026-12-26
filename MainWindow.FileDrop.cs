using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static ExplorerPanel.Native;

namespace ExplorerPanel;

/// <summary>Перетаскивание файлов и папок, из панели и в панель: Shift — перенести, Ctrl — скопировать.</summary>
public partial class MainWindow
{
    private const string DropMark = "drop"; // Tag строки, над которой держат файлы; по нему стиль её подсвечивает

    private readonly DispatcherTimer _dropLeave = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _dropHover = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _noticeEnd = new() { Interval = TimeSpan.FromSeconds(5) };
    private string[]? _dropFiles;
    private FrameworkElement? _dropRow;
    private GhostWindow? _dropGhost;
    private GhostWindow? _itemGhost; // тащат что-то из самой панели

    private void InitFileDrop()
    {
        AllowDrop = true;
        // DragLeave приходит и при переходе между строками, поэтому уход подтверждаем паузой.
        _dropLeave.Tick += (_, _) => EndFileDrop();
        _dropHover.Tick += (_, _) =>
        {
            _dropHover.Stop();
            if (_dropRow?.DataContext is FolderNode node) node.IsExpanded = true;
        };
        _noticeEnd.Tick += (_, _) => { _noticeEnd.Stop(); Status.Visibility = Visibility.Collapsed; };
    }

    /// <summary>Тащит папку или файл из панели. С Shift или Ctrl это обычное перетаскивание Windows, без них — «открыть».</summary>
    private void DragItem(string path, ImageSource? icon)
    {
        // Диски и личные папки Windows («Документы» и другие) можно только копировать.
        bool system = _roots.Any(r => FileTransfer.Same(r.Path, path));
        bool released = false;
        _itemGhost = new GhostWindow(this, icon);
        QueryContinueDragEventHandler query = (_, e) =>
        {
            e.Handled = true;
            bool? move = MoveOrCopy(e.KeyStates);
            bool allowed = move != null && !(system && move == true);
            GetCursorPos(out var p);
            if (e.EscapePressed) e.Action = DragAction.Cancel;
            else if (e.KeyStates.HasFlag(DragDropKeyStates.LeftMouseButton))
            {
                e.Action = DragAction.Continue;
                ShowDropLine(move == null && OverFavorites(p) ? p : null);
                // Над панелью с зажатой клавишей подпись ставит TrackFiles: он знает папку под курсором.
                if (!allowed || !OverPanel(p)) _itemGhost!.Follow(p, ItemText(path, p, move, allowed));
            }
            else
            {
                // Без клавиш бросок до других программ не доходит, иначе они сами решили бы перенести файл.
                e.Action = allowed ? DragAction.Drop : DragAction.Cancel;
                released = move == null;
            }
        };
        GiveFeedbackEventHandler feedback = (_, e) =>
        {
            e.Handled = true;
            e.UseDefaultCursors = MoveOrCopy(Keys()) != null;
            if (!e.UseDefaultCursors) Mouse.SetCursor(Cursors.Arrow);
        };
        DragDrop.AddQueryContinueDragHandler(this, query);
        DragDrop.AddGiveFeedbackHandler(this, feedback);
        try
        {
            DragDrop.DoDragDrop(this, new DataObject(DataFormats.FileDrop, new[] { path }),
                system ? DragDropEffects.Copy : DragDropEffects.Copy | DragDropEffects.Move);
        }
        catch (COMException) { released = false; }
        finally
        {
            DragDrop.RemoveQueryContinueDragHandler(this, query);
            DragDrop.RemoveGiveFeedbackHandler(this, feedback);
            _itemGhost.Close();
            _itemGhost = null;
            ShowDropLine(null);
            EndFileDrop();
        }
        if (!released) return;
        GetCursorPos(out var at);
        if (OverFavorites(at)) _ = Pin(path, FavoriteSlot(at).Index);
        else if (!OverPanel(at)) Open(path, at);
    }

    private string ItemText(string path, POINT p, bool? move, bool allowed) => move switch
    {
        null when OverFavorites(p) => FavoriteIndex(path) < 0 ? Texts.Pin : Texts.MoveHere,
        null when OverPanel(p) => Texts.KeysHint,
        null => Texts.OpenItem(FolderNode.NameOf(path)),
        _ when !allowed => Texts.CopyOnly,
        true => Texts.MoveItem(FolderNode.NameOf(path)),
        false => Texts.CopyItem(FolderNode.NameOf(path)),
    };

    private static DragDropKeyStates Keys() =>
        (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? DragDropKeyStates.ShiftKey : 0)
        | (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? DragDropKeyStates.ControlKey : 0);

    /// <summary>true — перенести, false — копировать, null — ни то ни другое.</summary>
    private static bool? MoveOrCopy(DragDropKeyStates keys)
    {
        bool shift = keys.HasFlag(DragDropKeyStates.ShiftKey), ctrl = keys.HasFlag(DragDropKeyStates.ControlKey);
        return shift == ctrl ? null : shift;
    }

    protected override void OnPreviewDragEnter(DragEventArgs e) => TrackFiles(e);
    protected override void OnPreviewDragOver(DragEventArgs e) => TrackFiles(e);

    protected override void OnPreviewDragLeave(DragEventArgs e)
    {
        if (_dropFiles != null) _dropLeave.Start();
    }

    protected override void OnPreviewDrop(DragEventArgs e)
    {
        var (move, target, _) = TrackFiles(e);
        var files = _dropFiles;
        EndFileDrop();
        if (files == null) return;
        // Файлы переносим сами. Если ответить источнику «Move», он может удалить их ещё раз.
        if (move != false) e.Effects = DragDropEffects.None;
        if (move is { } m && target != null) Transfer(files, target, m);
    }

    /// <summary>Решает, что будет при отпускании: move == null — ничего.</summary>
    private (bool? Move, string? Target, string Text) TrackFiles(DragEventArgs e)
    {
        _dropLeave.Stop();
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (_dropFiles == null)
        {
            try { _dropFiles = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null; }
            catch (COMException) { }
            if (_dropFiles is not { Length: > 0 }) { _dropFiles = null; return (null, null, ""); }
        }

        var row = (FrameworkElement?)Ancestor<TreeViewItem>(e.OriginalSource) ?? Ancestor<ListBoxItem>(e.OriginalSource);
        var target = FolderOf(row?.DataContext)?.Path;
        if (target != null && File.Exists(target)) target = FileTransfer.ParentOf(target); // бросили на файл — значит, в его папку
        bool plainItem = _itemGhost != null && MoveOrCopy(e.KeyStates) == null;
        MarkRow(target == null || plainItem ? null : row);
        ScrollNearEdge(e);

        var plan = Plan(e, target);
        if (plan.Move is { } move) e.Effects = move ? DragDropEffects.Move : DragDropEffects.Copy;
        if (plainItem) return plan;
        GetCursorPos(out var p);
        (_itemGhost ?? (_dropGhost ??= new GhostWindow(this, null))).Follow(p, plan.Text);
        return plan;
    }

    private (bool? Move, string? Target, string Text) Plan(DragEventArgs e, string? target)
    {
        if (target == null) return (null, null, Texts.PointAtFolder);
        if (MoveOrCopy(e.KeyStates) is not { } shift) return (null, target, Texts.KeysHint);
        if (FileTransfer.Refusal(_dropFiles!, target, shift) is { } reason) return (null, target, reason);
        if (!e.AllowedEffects.HasFlag(shift ? DragDropEffects.Move : DragDropEffects.Copy))
            return (null, target, shift ? Texts.SourceCopyOnly : Texts.SourceNoCopy);
        return (shift, target, shift ? Texts.MoveTo(FolderNode.NameOf(target)) : Texts.CopyTo(FolderNode.NameOf(target)));
    }

    private void MarkRow(FrameworkElement? row)
    {
        if (row == _dropRow) return;
        if (_dropRow != null) _dropRow.Tag = null;
        _dropRow = row;
        _dropHover.Stop();
        if (row == null) return;
        row.Tag = DropMark;
        _dropHover.Start(); // задержались над папкой — раскрываем
    }

    private void ScrollNearEdge(DragEventArgs e)
    {
        if (Ancestor<ScrollViewer>(e.OriginalSource) is not { } viewer) return;
        double y = e.GetPosition(viewer).Y;
        if (y < 20) viewer.LineUp();
        else if (y > viewer.ActualHeight - 20) viewer.LineDown();
    }

    private void EndFileDrop()
    {
        _dropLeave.Stop();
        MarkRow(null);
        _dropFiles = null;
        _dropGhost?.Close();
        _dropGhost = null;
    }

    private async void Transfer(string[] files, string target, bool move)
    {
        Activate(); // чтобы вопросы Windows не оказались под другими окнами
        var result = await FileTransfer.RunAsync(files, target, move);
        if (_closing) return;
        var name = FolderNode.NameOf(target);
        Notice(result switch
        {
            TransferResult.Done => move ? Texts.Moved(name, files.Length) : Texts.Copied(name, files.Length),
            TransferResult.Cancelled => Texts.Cancelled,
            _ => move ? Texts.MoveFailed(name) : Texts.CopyFailed(name),
        });
    }

    private void Notice(string text)
    {
        if (Results.IsVisible) return; // строка занята поиском
        ShowStatus(text);
        _noticeEnd.Stop();
        _noticeEnd.Start();
    }
}
