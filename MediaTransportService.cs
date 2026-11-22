using System.IO;
using System.Windows;
using System.Windows.Interop;
using Windows.Media;
using Windows.Storage.Streams;

namespace Capsaicin;

/// <summary>
/// Windows "System Media Transport Controls": the volume pop-up with track info and cover art, and keyboard /
/// headset / Bluetooth media keys that work even while Capsaicin is in the background.
/// </summary>
internal sealed class MediaTransportService : IDisposable
{
    private readonly Window window;
    private SystemMediaTransportControls? controls;
    private string lastKey = "";

    public event Action? PlayRequested;
    public event Action? PauseRequested;
    public event Action? NextRequested;
    public event Action? PreviousRequested;
    public event Action? StopRequested;

    public MediaTransportService(Window window)
    {
        this.window = window;
    }

    public bool Start()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return false;

            controls = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
            controls.IsEnabled = true;
            controls.IsPlayEnabled = true;
            controls.IsPauseEnabled = true;
            controls.IsStopEnabled = true;
            controls.IsNextEnabled = true;
            controls.IsPreviousEnabled = true;
            controls.PlaybackStatus = MediaPlaybackStatus.Closed;
            controls.ButtonPressed += OnButtonPressed;
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Capsaicin SMTC unavailable: " + ex.Message);
            controls = null;
            return false;
        }
    }

    private void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        Action? action = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => PlayRequested,
            SystemMediaTransportControlsButton.Pause => PauseRequested,
            SystemMediaTransportControlsButton.Next => NextRequested,
            SystemMediaTransportControlsButton.Previous => PreviousRequested,
            SystemMediaTransportControlsButton.Stop => StopRequested,
            _ => null
        };
        if (action is null) return;
        window.Dispatcher.BeginInvoke(action);
    }

    /// <summary>Pushes the current song and play state to Windows. Cheap to call often: it only updates when something changed.</summary>
    public void Update(string? title, string? artist, string? album, string key, bool playing, bool hasMedia, Func<byte[]?>? coverProvider)
    {
        if (controls is null) return;
        try
        {
            controls.PlaybackStatus = !hasMedia
                ? MediaPlaybackStatus.Stopped
                : playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;

            if (key == lastKey) return;
            lastKey = key;

            var updater = controls.DisplayUpdater;
            updater.ClearAll();
            if (!hasMedia)
            {
                updater.Update();
                return;
            }

            updater.Type = MediaPlaybackType.Music;
            updater.MusicProperties.Title = title ?? "";
            updater.MusicProperties.Artist = artist ?? "";
            updater.MusicProperties.AlbumTitle = album ?? "";

            byte[]? cover = null;
            try { cover = coverProvider?.Invoke(); } catch { }
            if (cover is { Length: > 0 })
            {
                var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(cover);
                    writer.StoreAsync().AsTask().GetAwaiter().GetResult();
                    writer.DetachStream();
                }
                updater.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
            }
            updater.Update();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Capsaicin SMTC update failed: " + ex.Message);
        }
    }

    public void Dispose()
    {
        try
        {
            if (controls is not null)
            {
                controls.ButtonPressed -= OnButtonPressed;
                controls.IsEnabled = false;
            }
        }
        catch { }
        controls = null;
    }
}
