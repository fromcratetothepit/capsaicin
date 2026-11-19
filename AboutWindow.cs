using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Capsaicin;

/// <summary>Help → About Capsaicin: version, build, install and data locations, credits.</summary>
internal sealed class AboutWindow : Window
{
    public AboutWindow(MainWindow owner)
    {
        Owner = owner;
        owner.ApplyThemeTo(this);
        Title = "About Capsaicin";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        string version = UpdateService.CurrentVersionText;
        string buildId = UpdateService.RunningBuildId;
        string installDir = AppContext.BaseDirectory.TrimEnd('\\', '/');

        var root = new StackPanel { Margin = new Thickness(26, 22, 26, 20) };

        // Logo + name + version
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var logo = new Border
        {
            Width = 72, Height = 72, CornerRadius = new CornerRadius(16), ClipToBounds = true,
            Margin = new Thickness(0, 0, 18, 0),
            Child = new Image
            {
                Source = new BitmapImage(new Uri("pack://application:,,,/Capsaicin;component/CapsaicinLogo.jpg")),
                Stretch = Stretch.UniformToFill
            }
        };
        DockPanel.SetDock(logo, Dock.Left);
        header.Children.Add(logo);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = "Capsaicin", FontSize = 28, FontWeight = FontWeights.Bold,
            Foreground = (Brush)owner.FindResource("SpiceBrush")
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = $"Version {version}", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)owner.FindResource("Accent"), Margin = new Thickness(0, 2, 0, 0)
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = "Audiophile & cinema media center for Windows", FontSize = 12, Opacity = 0.75,
            Margin = new Thickness(0, 4, 0, 0)
        });
        header.Children.Add(titleStack);
        root.Children.Add(header);

        // Details
        var details = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddRow(details, "Build", string.IsNullOrEmpty(buildId) ? "Development build" : buildId[..Math.Min(8, buildId.Length)]);
        AddRow(details, "Installed in", installDir);
        AddRow(details, "Library data", AppPaths.DataDirectory);
        AddRow(details, "Audio engine", "NAudio 2.2.1 · WASAPI Shared / Exclusive");
        AddRow(details, "Tags", "TagLibSharp 2.3.0");
        AddRow(details, "Runtime", $".NET {Environment.Version}");
        AddRow(details, "Windows", Environment.OSVersion.VersionString);
        root.Children.Add(details);

        root.Children.Add(new TextBlock
        {
            Text = "Artwork and info from MusicBrainz, iTunes Search, Deezer, LRCLIB, SomaFM and Radio Browser.",
            FontSize = 11, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16)
        });

        // Buttons
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(MakeButton("Check for Updates", () => { Close(); owner.RunUpdateCheck(); }));
        buttons.Children.Add(MakeButton("GitHub Page", () =>
            MainWindow.OpenUrl($"https://github.com/{UpdateService.RepoOwner}/{UpdateService.RepoName}")));
        buttons.Children.Add(MakeButton("Copy Info", () =>
        {
            try
            {
                Clipboard.SetText(
                    $"Capsaicin {version} (build {buildId})\nInstalled in: {installDir}\n" +
                    $".NET {Environment.Version} · {Environment.OSVersion.VersionString}");
            }
            catch { }
        }));
        buttons.Children.Add(MakeButton("Close", Close));
        root.Children.Add(buttons);

        Content = root;
    }

    private static void AddRow(Grid grid, string label, string value)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var l = new TextBlock { Text = label, Opacity = 0.6, FontSize = 12, Margin = new Thickness(0, 3, 16, 3) };
        var v = new TextBox
        {
            Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromRgb(234, 241, 246)), FontSize = 12,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(0)
        };
        Grid.SetRow(l, row);
        Grid.SetRow(v, row);
        Grid.SetColumn(v, 1);
        grid.Children.Add(l);
        grid.Children.Add(v);
    }

    private static Button MakeButton(string text, Action onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0), FontSize = 12 };
        b.Click += (_, _) => onClick();
        return b;
    }
}
