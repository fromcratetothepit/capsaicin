using System.Windows;

namespace StrugglzMedia;

public partial class JellyfinDialog : Window
{
    private static string lastServerUrl = "http://192.168.4.32:8096";

    public string Url => JellyfinClient.NormalizeServerUrl(Server.Text);
    public string Token => JellyfinClient.CleanToken(KeyBox.Text);
    public string Username => UsernameBox.Text.Trim();
    public string UserPassword => UserPasswordBox.Password;

    public JellyfinDialog()
    {
        InitializeComponent();
        Server.Text = lastServerUrl;
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Url))
        {
            MessageBox.Show(this, "Please enter your Jellyfin Server URL.", "Connect Jellyfin", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (string.IsNullOrWhiteSpace(Token) && string.IsNullOrWhiteSpace(Username))
        {
            MessageBox.Show(this, "Please paste your Jellyfin API Key OR enter your Jellyfin Username & Password.", "Connect Jellyfin", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        lastServerUrl = Url;
        DialogResult = true;
    }
}
