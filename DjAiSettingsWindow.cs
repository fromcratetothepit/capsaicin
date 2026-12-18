using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Capsaicin;

/// <summary>
/// "AI DJ Settings": choose ChatGPT, Gemini or Claude, paste your own API key and optionally a model name.
/// Built in code (no XAML) so it stays a single small file. The key is saved DPAPI-encrypted.
/// </summary>
public sealed class DjAiSettingsWindow : Window
{
    private readonly DjAiSettings settings;
    private readonly ComboBox providerBox = new() { Margin = new Thickness(0, 4, 0, 10) };
    private readonly PasswordBox keyBox = new() { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBox modelBox = new() { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock keyLinkText = new() { FontSize = 11.5, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock modelHint = new() { FontSize = 11, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap };

    public DjAiSettingsWindow(DjAiSettings current)
    {
        settings = current;
        Title = "AI DJ Settings";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x10, 0x15));
        Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xF1, 0xF6));
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        try { Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PremiumTheme.xaml") }); } catch { }

        var muted = new SolidColorBrush(Color.FromRgb(0x96, 0xAA, 0xB9));
        keyLinkText.Foreground = muted;
        modelHint.Foreground = muted;

        foreach (DjAiProvider p in Enum.GetValues<DjAiProvider>())
            providerBox.Items.Add(new ComboBoxItem { Content = DjAiSettings.ProviderName(p), Tag = p });
        providerBox.SelectedIndex = (int)settings.Provider;
        providerBox.SelectionChanged += (_, _) => UpdateProviderText();
        modelBox.Text = settings.Model;

        var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
        panel.Children.Add(new TextBlock
        {
            Text = "✨ AI DJ", FontSize = 18, FontWeight = FontWeights.Black, Margin = new Thickness(0, 0, 0, 6),
            Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0xE1, 0xC6))
        });
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = muted, Margin = new Thickness(0, 0, 0, 14),
            Text = "Connect your own AI account and it will plan DJ sets from your library: which songs, what order, and how to mix " +
                   "between them. Capsaicin does the actual mixing. Only song titles, artists, albums and BPMs are sent, never your music. " +
                   "Using an API key may cost a little on your AI account (a set is one short request)."
        });

        panel.Children.Add(Label("AI service"));
        panel.Children.Add(providerBox);
        panel.Children.Add(Label(settings.IsConfigured ? "API key (saved; leave empty to keep it)" : "API key"));
        panel.Children.Add(keyBox);
        panel.Children.Add(keyLinkText);
        panel.Children.Add(Label("Model (optional)"));
        panel.Children.Add(modelBox);
        panel.Children.Add(modelHint);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (settings.IsConfigured)
        {
            var remove = new Button { Content = "Remove key", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
            remove.Click += (_, _) =>
            {
                settings.ApiKeyProtected = "";
                settings.Save(null);
                DialogResult = false;
            };
            buttons.Children.Add(remove);
        }
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var save = new Button { Content = "Save", Padding = new Thickness(16, 5, 16, 5), IsDefault = true };
        save.Click += Save_Click;
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        panel.Children.Add(buttons);

        Content = panel;
        UpdateProviderText();
    }

    private DjAiProvider SelectedProvider =>
        providerBox.SelectedItem is ComboBoxItem { Tag: DjAiProvider p } ? p : DjAiProvider.Claude;

    private void UpdateProviderText()
    {
        var p = SelectedProvider;
        string url = DjAiSettings.KeyPage(p);
        keyLinkText.Inlines.Clear();
        keyLinkText.Inlines.Add(new Run("Get a key: "));
        var link = new Hyperlink(new Run(url)) { NavigateUri = new Uri(url), Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0xE1, 0xC6)) };
        link.RequestNavigate += (_, e) =>
        {
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
            e.Handled = true;
        };
        keyLinkText.Inlines.Add(link);
        modelHint.Text = $"Leave empty to use {DjAiSettings.DefaultModel(p)}. Model names change over time; type any model your account has.";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var provider = SelectedProvider;
        string key = keyBox.Password.Trim();
        bool providerChanged = provider != settings.Provider;
        if (key.Length == 0 && (!settings.IsConfigured || providerChanged))
        {
            MessageBox.Show(this, "Paste your API key from " + DjAiSettings.ProviderName(provider) + ".", "AI DJ",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        settings.Provider = provider;
        settings.Model = modelBox.Text.Trim();
        settings.Save(key.Length > 0 ? key : null);
        DialogResult = true;
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 12 };
}
