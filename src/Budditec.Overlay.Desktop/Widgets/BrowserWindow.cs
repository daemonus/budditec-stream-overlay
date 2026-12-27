using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Budditec.Overlay.Core.Settings;

namespace Budditec.Overlay.Desktop.Widgets;

/// <summary>
/// Web pages made as OBS browser sources (alerts, redeem effects), stacked in one transparent box. Pages are
/// muted, since OBS plays their sound on stream.
/// </summary>
/// <remarks>
/// The pages are native web views (WebView2 on Windows), which Avalonia can't draw over, so they're hidden in edit
/// mode to show the frame and let the window be dragged.
/// </remarks>
public sealed class BrowserWindow : OverlayWindow
{
    // OBS's default browser source CSS, which pages made for OBS expect.
    private const string ObsCss = """
        (() => {
            const style = document.createElement('style');
            style.textContent = 'body { background-color: rgba(0, 0, 0, 0); margin: 0px auto; overflow: hidden; }';
            (document.head ?? document.documentElement).appendChild(style);
        })();
        """;

    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Budditec.Overlay", "WebView2");

    private readonly Panel _pages = new();
    private List<string> _urls = [];

    public BrowserWindow(BrowserWidgetSettings settings, WidgetBounds? savedBounds)
        : base(settings.Id, settings.Name, new WidgetBounds(0, 0, 1280, 720), savedBounds)
    {
        Body = _pages;
        // New widgets cover the main screen, since effects often fill the screen.
        if (savedBounds is null && Screens.Primary is { } screen)
        {
            Position = screen.Bounds.Position;
            Width = screen.Bounds.Width / screen.Scaling;
            Height = screen.Bounds.Height / screen.Scaling;
        }
        Update(settings);
    }

    /// <summary>Applies a renamed widget or changed pages; unchanged pages keep running.</summary>
    public void Update(BrowserWidgetSettings settings)
    {
        SetTitle(settings.Name);
        if (_urls.SequenceEqual(settings.Urls)) return;
        _urls = [.. settings.Urls];
        _pages.Children.Clear();
        foreach (var url in _urls) _pages.Children.Add(CreatePage(new Uri(url)));
    }

    public void Reload()
    {
        foreach (var page in _pages.Children.OfType<NativeWebView>()) page.Refresh();
    }

    protected override void OnEditingChanged(bool editing) => _pages.IsVisible = !editing;

    private static NativeWebView CreatePage(Uri url)
    {
        var page = new NativeWebView { Background = Brushes.Transparent, Focusable = false };
        page.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs windows)
            {
                windows.UserDataFolder = DataFolder;
                windows.AdditionalBrowserArguments = "--mute-audio --autoplay-policy=no-user-gesture-required";
            }
        };
        page.NavigationCompleted += async (_, e) =>
        {
            if (e.IsSuccess) await page.InvokeScript(ObsCss);
        };
        page.NewWindowRequested += (_, e) => e.Handled = true;
        page.Source = url;
        return page;
    }
}
