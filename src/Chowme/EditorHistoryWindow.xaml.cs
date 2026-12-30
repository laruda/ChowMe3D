using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Core;
using Chowme.Services;

namespace Chowme;

/// <summary>One row of the Editor History window: the step number in execution order, its label and state.</summary>
public sealed class EditorHistoryItem
{
    public int Order { get; init; }
    public string OrderText => $"{Order}.";
    public string Label { get; init; } = "";
    public string StateText { get; init; } = "";
    public bool IsApplied { get; init; }
    public bool IsCurrent { get; init; }
}

/// <summary>Non-modal History window of the Animation Editor. Lists every undo and redo step with its order
/// number (1 = first change), marks the current state and jumps to the clicked step.</summary>
public partial class EditorHistoryWindow : Window
{
    private readonly AnimationEditorWindow _editor;
    private readonly AnimationEditSession _session;

    public EditorHistoryWindow(AnimationEditorWindow editor, AnimationEditSession session)
    {
        _editor = editor;
        _session = session;
        InitializeComponent();
        Loaded += (_, _) => { RefreshHistory(); HistoryList.Focus(); };
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnHistoryMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (FindItem(e.OriginalSource) is not EditorHistoryItem item) return;
        JumpTo(item.Order);
        e.Handled = true;
    }

    private static EditorHistoryItem? FindItem(object source)
    {
        DependencyObject? current = source as DependencyObject;
        while (current != null)
        {
            if (current is FrameworkElement fe && fe.DataContext is EditorHistoryItem item) return item;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void JumpTo(int order)
    {
        int applied = _session.UndoHistoryKinds.Count;
        bool changed = false;
        if (order < applied) changed = _session.UndoTo(applied - order) > 0;
        else if (order > applied) changed = _session.RedoTo(order - applied) > 0;
        if (changed) _editor.OnHistoryWindowChanged();
        RefreshHistory();
    }

    private static string KindLabel(AnimationUndoKind kind) =>
        Loc.T("yoink.editor.undo.kind." + kind.ToString().ToLowerInvariant());

    /// <summary>Rebuilds the numbered list from the session undo and redo stacks.</summary>
    public void RefreshHistory()
    {
        if (!IsLoaded) return;
        TitleText.Text = Loc.T("yoink.editor.history.title");
        HintText.Text = Loc.T("yoink.editor.history.hint");
        var undo = _session.UndoHistoryKinds; // newest first
        var redo = _session.RedoHistoryKinds; // newest first: the next redo step comes first
        int applied = undo.Count;
        var items = new List<EditorHistoryItem>();
        for (int i = 0; i < undo.Count; i++)
        {
            int order = i + 1;
            bool current = order == applied;
            items.Add(new EditorHistoryItem
            {
                Order = order,
                Label = KindLabel(undo[undo.Count - 1 - i]),
                IsApplied = true,
                IsCurrent = current,
                StateText = current ? Loc.T("yoink.editor.history.current") : ""
            });
        }
        for (int i = 0; i < redo.Count; i++)
        {
            items.Add(new EditorHistoryItem
            {
                Order = applied + i + 1,
                Label = KindLabel(redo[i]),
                IsApplied = false,
                IsCurrent = false,
                StateText = Loc.T("yoink.editor.history.redo")
            });
        }
        HistoryList.ItemsSource = items;
        EmptyText.Text = Loc.T("yoink.editor.history.empty");
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FooterText.Text = Loc.F("yoink.editor.history.footer", applied, items.Count);
    }
}
