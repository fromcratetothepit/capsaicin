using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Capsaicin;

// DJ mode host: the DJ button (bottom bar, next to EQ) swaps the big stage for DjPanel; ✕ Exit DJ Mode swaps it back.
// While DJ mode is open, double-clicking a song loads it onto a deck instead of playing it, and the song list's
// right-click menu has Load to Deck A / B. DjPanel has its own audio output (DjEngine), so the normal player is
// stopped first. See DjPanel.xaml(.cs), DjEngine.cs, DjAnalysis.cs, DjAiPlanner.cs.
public partial class MainWindow
{
    private DjPanel? djPanel;
    private bool djMode;

    private void ToggleDj_Click(object sender, RoutedEventArgs e)
    {
        if (djMode) ExitDjMode();
        else EnterDjMode();
    }

    private void EnterDjMode()
    {
        if (djMode) return;
        Stop_Click(this, new RoutedEventArgs()); // one audio output at a time

        if (djPanel == null)
        {
            djPanel = new DjPanel
            {
                LibraryProvider = () => allEntries,
                DeviceIdProvider = () => eqEngine.SelectedDeviceId
            };
            djPanel.ExitRequested += ExitDjMode;
            if (HomePanel.Parent is Panel stage)
            {
                Grid.SetRow(djPanel, Grid.GetRow(HomePanel));
                Grid.SetRowSpan(djPanel, Grid.GetRowSpan(HomePanel));
                Grid.SetColumn(djPanel, Grid.GetColumn(HomePanel));
                Grid.SetColumnSpan(djPanel, Grid.GetColumnSpan(HomePanel));
                Panel.SetZIndex(djPanel, 45);
                stage.Children.Add(djPanel);
            }
        }

        HookDjDrag();
        djMode = true;
        djPanel.Visibility = Visibility.Visible;
        djPanel.Activate();
        DjPanelBtnText.Text = "DJ ✕";
        SetScanStatus("DJ mode: double-click songs to load them onto the decks.");
    }

    private void ExitDjMode()
    {
        if (!djMode || djPanel == null) return;
        djMode = false;
        djPanel.Deactivate();
        djPanel.Visibility = Visibility.Collapsed;
        DjPanelBtnText.Text = "🎧 DJ";
        SetScanStatus("Left DJ mode.");
    }

    /// <summary>Called from MediaList_DoubleClick: in DJ mode a double-click loads the song onto a deck.</summary>
    private bool TryLoadIntoDj(MediaEntry entry)
    {
        if (!djMode || djPanel == null) return false;
        if (!DjPanel.CanLoad(entry))
        {
            SetScanStatus("DJ decks play local music files only (not video, radio or streams).");
            return true;
        }
        djPanel.LoadSmart(entry);
        return true;
    }

    private void ContextLoadDeckA_Click(object sender, RoutedEventArgs e) => LoadSelectedToDeck(deckB: false);
    private void ContextLoadDeckB_Click(object sender, RoutedEventArgs e) => LoadSelectedToDeck(deckB: true);

    private void LoadSelectedToDeck(bool deckB)
    {
        if (MediaList.SelectedItem is not MediaEntry entry) return;
        if (!DjPanel.CanLoad(entry))
        {
            MessageBox.Show(this, "DJ decks play local music files only (not video, radio or streams).", "DJ Mode",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        EnterDjMode();
        djPanel?.LoadToDeck(entry, deckB);
    }

    // ---- Drag songs from the song list onto a deck (DJ mode only) ----

    private Point djDragStart;
    private MediaEntry? djDragEntry;
    private bool djDragHooked;

    private void HookDjDrag()
    {
        if (djDragHooked) return;
        djDragHooked = true;
        MediaList.PreviewMouseLeftButtonDown += (_, e) =>
        {
            djDragEntry = null;
            if (!djMode) return;
            djDragStart = e.GetPosition(MediaList);
            djDragEntry = EntryUnder(e.OriginalSource as DependencyObject);
        };
        MediaList.PreviewMouseMove += (_, e) =>
        {
            if (!djMode || djDragEntry == null || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(MediaList);
            if (Math.Abs(p.X - djDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - djDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var entry = djDragEntry;
            djDragEntry = null;
            if (!DjPanel.CanLoad(entry)) return;
            DragDrop.DoDragDrop(MediaList, new DataObject(DjPanel.DragFormat, entry), DragDropEffects.Copy);
        };
    }

    private static MediaEntry? EntryUnder(DependencyObject? source)
    {
        while (source != null && source is not ListBoxItem)
            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        return (source as ListBoxItem)?.DataContext as MediaEntry;
    }
}
