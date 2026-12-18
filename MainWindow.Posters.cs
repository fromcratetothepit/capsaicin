using System.Windows;
using System.Windows.Controls;

namespace Capsaicin;

// Jellyfin poster grid: when the ☁ Jellyfin filter is active, the left list (MediaList) shows movie / show posters
// in a wrapping card grid instead of text rows. Same ListBox, so double-click to play, the right-click menu and
// selection all keep working. Templates live in MainWindow.xaml (PosterCardTemplate, PosterPanelTemplate,
// PosterCardContainerStyle); images come from MediaEntry.Poster (PosterCache), links from JellyfinClient.GetPosterUrl.
public partial class MainWindow
{
    private bool listRowLayoutSaved;
    private DataTemplate? listRowTemplate;
    private ItemsPanelTemplate? listRowPanel;
    private Style? listRowContainerStyle;
    private bool posterLayoutActive;

    private void ApplyMediaListLayout(bool posters)
    {
        if (posters == posterLayoutActive) return;

        if (!listRowLayoutSaved)
        {
            listRowTemplate = MediaList.ItemTemplate;
            listRowPanel = MediaList.ItemsPanel;
            listRowContainerStyle = MediaList.ItemContainerStyle;
            listRowLayoutSaved = true;
        }

        posterLayoutActive = posters;
        if (posters)
        {
            MediaList.ItemTemplate = (DataTemplate)FindResource("PosterCardTemplate");
            MediaList.ItemsPanel = (ItemsPanelTemplate)FindResource("PosterPanelTemplate");
            MediaList.ItemContainerStyle = (Style)FindResource("PosterCardContainerStyle");
        }
        else
        {
            MediaList.ItemTemplate = listRowTemplate;
            MediaList.ItemsPanel = listRowPanel;
            MediaList.ItemContainerStyle = listRowContainerStyle;
        }
    }
}
