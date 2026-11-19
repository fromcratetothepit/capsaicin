using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Capsaicin;

// Classic menu bar (File / Edit / View / Playback / Help), Preferences and About.
public partial class MainWindow
{
    private bool autoCheckUpdates = true;

    internal bool AutoCheckUpdates
    {
        get => autoCheckUpdates;
        set
        {
            autoCheckUpdates = value;
            SaveLibraryStateInBackground();
        }
    }

    internal int CurrentThemeIndex => currentThemeIndex;
    internal IReadOnlyList<string> ThemeNames => Themes.Select(t => t.Name).ToList();
    internal string? SelectedOutputDeviceId => eqEngine.SelectedDeviceId;
    internal bool ExclusiveModeEnabled => ExclusiveModeCheck.IsChecked == true;
    internal bool DspBypassEnabled => BitPerfectCheck.IsChecked == true;

    private void InitializeMenu()
    {
        Title = $"Capsaicin {UpdateService.CurrentVersionText} — Audiophile & Cinema Media Center";

        ThemeMenu.Items.Clear();
        for (int i = 0; i < Themes.Length; i++)
        {
            int index = i;
            var item = new MenuItem { Header = Themes[i].Name };
            item.Click += (_, _) => SetTheme(index);
            ThemeMenu.Items.Add(item);
        }
        ThemeMenu.SubmenuOpened += (_, _) =>
        {
            for (int i = 0; i < ThemeMenu.Items.Count; i++)
                if (ThemeMenu.Items[i] is MenuItem mi) mi.IsChecked = i == currentThemeIndex;
        };
    }

    /// <summary>Ctrl+O / Ctrl+F / Ctrl+, shortcuts. Returns true when handled.</summary>
    private bool HandleMenuShortcut(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return false;
        switch (e.Key)
        {
            case Key.O:
                OpenFile_Click(this, new RoutedEventArgs());
                return true;
            case Key.F:
                MenuFind_Click(this, new RoutedEventArgs());
                return true;
            case Key.OemComma:
                MenuPreferences_Click(this, new RoutedEventArgs());
                return true;
        }
        return false;
    }

    // ---------- Settings applied from Preferences (go through the same controls as the main window) ----------

    internal void SetTheme(int index)
    {
        ApplyTheme(index);
        SaveLibraryStateInBackground();
    }

    internal void SetOutputDevice(string id) => DacDeviceCombo.SelectedValue = id;

    internal void SetExclusiveMode(bool enabled) => ExclusiveModeCheck.IsChecked = enabled;

    internal void SetDspBypass(bool enabled) => BitPerfectCheck.IsChecked = enabled;

    // ---------- Menu handlers ----------

    private void MenuExit_Click(object sender, RoutedEventArgs e) => Close();

    private void MenuFind_Click(object sender, RoutedEventArgs e)
    {
        if (sidebarMode != SidebarMode.Tracks) TabTracks_Click(sender, e);
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void MenuPreferences_Click(object sender, RoutedEventArgs e)
    {
        new PreferencesWindow(this).ShowDialog();
    }

    private void PlaybackMenu_Opened(object sender, RoutedEventArgs e)
    {
        ShuffleMenuItem.IsChecked = isShuffle;
        ExclusiveMenuItem.IsChecked = ExclusiveModeCheck.IsChecked == true;
        BypassMenuItem.IsChecked = BitPerfectCheck.IsChecked == true;
    }

    private void MenuExclusive_Click(object sender, RoutedEventArgs e) =>
        ExclusiveModeCheck.IsChecked = ExclusiveModeCheck.IsChecked != true;

    private void MenuBypass_Click(object sender, RoutedEventArgs e) =>
        BitPerfectCheck.IsChecked = BitPerfectCheck.IsChecked != true;

    private void MenuReleaseNotes_Click(object sender, RoutedEventArgs e) => OpenUrl(UpdateService.ReleasesPage);

    private void MenuGitHub_Click(object sender, RoutedEventArgs e) =>
        OpenUrl($"https://github.com/{UpdateService.RepoOwner}/{UpdateService.RepoName}");

    private void MenuReportProblem_Click(object sender, RoutedEventArgs e)
    {
        string body = $"**Capsaicin version:** {UpdateService.CurrentVersionText}\n" +
                      $"**Windows:** {Environment.OSVersion.VersionString}\n\n" +
                      "**What happened:**\n\n\n**What I expected:**\n\n\n**Steps to reproduce:**\n1. \n";
        OpenUrl($"https://github.com/{UpdateService.RepoOwner}/{UpdateService.RepoName}/issues/new?body={Uri.EscapeDataString(body)}");
    }

    private void MenuAbout_Click(object sender, RoutedEventArgs e)
    {
        new AboutWindow(this).ShowDialog();
    }

    internal void RunUpdateCheck() => CheckForUpdate_Click(this, new RoutedEventArgs());

    internal static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    /// <summary>Gives a dialog the same control styles and current theme colors as the main window.</summary>
    internal void ApplyThemeTo(Window dialog)
    {
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Capsaicin;component/PremiumTheme.xaml")
        });
        foreach (object key in Resources.Keys)
            dialog.Resources[key] = Resources[key];
        dialog.Background = (System.Windows.Media.Brush)FindResource("Ink");
        dialog.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(234, 241, 246));
        dialog.FontFamily = FontFamily;
        dialog.Icon = Icon;
    }
}
