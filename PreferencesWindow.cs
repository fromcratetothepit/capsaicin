using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Capsaicin;

/// <summary>Edit → Preferences. Changes apply immediately and are saved with the library.</summary>
internal sealed class PreferencesWindow : Window
{
    public PreferencesWindow(MainWindow owner)
    {
        Owner = owner;
        owner.ApplyThemeTo(this);
        Title = "Capsaicin Preferences";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(24, 18, 24, 18) };

        // ----- Audio output -----
        root.Children.Add(SectionHeader("AUDIO OUTPUT", owner));

        var devices = AudioEqualizerEngine.GetOutputDevices();
        var deviceCombo = new ComboBox
        {
            ItemsSource = devices,
            DisplayMemberPath = nameof(AudioDeviceOption.Name),
            SelectedValuePath = nameof(AudioDeviceOption.Id),
            SelectedValue = owner.SelectedOutputDeviceId ?? "",
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        if (deviceCombo.SelectedIndex < 0) deviceCombo.SelectedIndex = 0;
        deviceCombo.SelectionChanged += (_, _) =>
        {
            if (deviceCombo.SelectedValue is string id) owner.SetOutputDevice(id);
        };
        root.Children.Add(FieldLabel("Output device"));
        root.Children.Add(deviceCombo);

        var exclusive = Check("WASAPI Exclusive: bit-perfect, takes over this device while playing", owner.ExclusiveModeEnabled);
        exclusive.Click += (_, _) => owner.SetExclusiveMode(exclusive.IsChecked == true);
        root.Children.Add(exclusive);

        var bypass = Check("Bypass all DSP (EQ, tube warmth, crossfeed, leveler)", owner.DspBypassEnabled);
        bypass.Click += (_, _) => owner.SetDspBypass(bypass.IsChecked == true);
        root.Children.Add(bypass);

        root.Children.Add(Hint("Bit-perfect needs all three: Exclusive on, DSP bypassed, volume at 100%."));

        // ----- Appearance -----
        root.Children.Add(SectionHeader("APPEARANCE", owner));
        var themeCombo = new ComboBox
        {
            ItemsSource = owner.ThemeNames,
            SelectedIndex = owner.CurrentThemeIndex,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 4)
        };
        themeCombo.SelectionChanged += (_, _) =>
        {
            if (themeCombo.SelectedIndex >= 0)
            {
                owner.SetTheme(themeCombo.SelectedIndex);
                owner.ApplyThemeTo(this);
            }
        };
        root.Children.Add(FieldLabel("Theme"));
        root.Children.Add(themeCombo);

        // ----- Updates -----
        root.Children.Add(SectionHeader("UPDATES", owner));
        root.Children.Add(new TextBlock
        {
            Text = $"You're running Capsaicin v{UpdateService.CurrentVersionText}",
            FontSize = 12, Margin = new Thickness(0, 0, 0, 6)
        });
        var autoUpdate = Check("Check for updates automatically (on startup and every 6 hours)", owner.AutoCheckUpdates);
        autoUpdate.Click += (_, _) => owner.AutoCheckUpdates = autoUpdate.IsChecked == true;
        root.Children.Add(autoUpdate);
        var checkNow = new Button
        {
            Content = "Check Now", HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 2, 0, 0), FontSize = 12
        };
        checkNow.Click += (_, _) => { Close(); owner.RunUpdateCheck(); };
        root.Children.Add(checkNow);

        // ----- Library -----
        root.Children.Add(SectionHeader("LIBRARY DATA", owner));
        root.Children.Add(new TextBlock
        {
            Text = AppPaths.DataDirectory, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
        });
        var openFolder = new Button
        {
            Content = "Open Folder", HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 5, 12, 5), FontSize = 12
        };
        openFolder.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDirectory}\"") { UseShellExecute = true });
            }
            catch { }
        };
        root.Children.Add(openFolder);

        // ----- Close -----
        var close = new Button
        {
            Content = "Done", HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true,
            Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(0, 18, 0, 0), FontSize = 12
        };
        close.Click += (_, _) => Close();
        root.Children.Add(close);

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 760 };
    }

    private static TextBlock SectionHeader(string text, MainWindow owner) => new()
    {
        Text = text, FontSize = 11, FontWeight = FontWeights.Bold,
        Foreground = (Brush)owner.FindResource("Accent"), Margin = new Thickness(0, 14, 0, 8)
    };

    private static TextBlock FieldLabel(string text) => new()
    {
        Text = text, FontSize = 11.5, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 4)
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text, FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0)
    };

    private static CheckBox Check(string text, bool isChecked) => new()
    {
        Content = text, IsChecked = isChecked, FontSize = 12, Margin = new Thickness(0, 0, 0, 6),
        Foreground = new SolidColorBrush(Color.FromRgb(220, 231, 240))
    };
}
