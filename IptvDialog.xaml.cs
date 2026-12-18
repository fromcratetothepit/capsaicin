using System.Windows;

namespace Capsaicin;

public partial class IptvDialog : Window
{
    // Remembered for this session only. The password is never kept here.
    private static string lastM3u = "";
    private static string lastServer = "";
    private static string lastUser = "";

    public string M3uSource => M3uBox.Text.Trim().Trim('"');
    public string XtreamServer => XtreamServerBox.Text.Trim();
    public string XtreamUser => XtreamUserBox.Text.Trim();
    public string XtreamPassword => XtreamPasswordBox.Password;
    public bool IncludeMovies => IncludeMoviesBox.IsChecked == true;
    public bool Remember => RememberBox.IsChecked == true;

    /// <summary>An M3U source wins when both are filled in.</summary>
    public bool UseXtream => string.IsNullOrWhiteSpace(M3uSource);

    public IptvDialog()
    {
        InitializeComponent();
        M3uBox.Text = lastM3u;
        XtreamServerBox.Text = lastServer;
        XtreamUserBox.Text = lastUser;

        // A remembered source (IptvSourceStore) fills in anything this session hasn't.
        var saved = IptvSourceStore.Load();
        if (saved != null)
        {
            RememberBox.IsChecked = true;
            IncludeMoviesBox.IsChecked = saved.IncludeMovies;
            if (M3uBox.Text.Length == 0 && XtreamServerBox.Text.Length == 0)
            {
                M3uBox.Text = saved.M3uSource;
                XtreamServerBox.Text = saved.XtreamServer;
                XtreamUserBox.Text = saved.XtreamUser;
            }
            if (string.Equals(XtreamServerBox.Text.Trim(), saved.XtreamServer, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(XtreamUserBox.Text.Trim(), saved.XtreamUser, StringComparison.Ordinal))
                XtreamPasswordBox.Password = IptvSourceStore.GetPassword(saved);
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose an M3U playlist",
            Filter = "M3U playlists|*.m3u;*.m3u8|All files|*.*"
        };
        if (picker.ShowDialog(this) == true)
            M3uBox.Text = picker.FileName;
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (UseXtream && (string.IsNullOrWhiteSpace(XtreamServer) || string.IsNullOrWhiteSpace(XtreamUser)))
        {
            MessageBox.Show(this, "Paste an M3U playlist URL (or pick a file), OR enter your Xtream server, username and password.",
                "Add Live TV", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        lastM3u = M3uSource;
        lastServer = XtreamServer;
        lastUser = XtreamUser;
        DialogResult = true;
    }
}
