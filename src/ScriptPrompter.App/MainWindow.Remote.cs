using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QRCoder;
using ScriptPrompter.Core.Remote;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.App;

/// <summary>
/// The phone remote: a small web page served on this computer's own network (never the internet),
/// off until the speaker turns it on. The phone's buttons do exactly what the keys do; the logic
/// lives in Core (<see cref="RemoteServer"/>, <see cref="ScriptNavigator"/>), this only routes it.
/// </summary>
public partial class MainWindow
{
    private readonly RemoteHub _remoteHub = new();
    private readonly DispatcherTimer _remoteTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private RemoteServer? _remoteServer;
    private ScriptDocument? _remoteDoc;
    private IReadOnlyList<ScriptSection> _remoteSections = [];
    private int _remoteScriptId;

    private void InitRemote()
    {
        _remoteHub.CommandReceived += (_, command) => Dispatcher.BeginInvoke(() => OnRemoteCommand(command));
        _remoteTimer.Tick += (_, _) => UpdateRemotePanel();
        RemotePopup.Opened += (_, _) =>
        {
            UpdateRemotePanel();
            _remoteTimer.Start();
        };
        RemotePopup.Closed += (_, _) => _remoteTimer.Stop();
        RemoteBox.IsChecked = _settings.RemoteEnabled;
        if (_settings.RemoteEnabled) StartRemote(showErrors: false);
        UpdateRemotePanel();
    }

    private void OnRemoteToggled(object sender, RoutedEventArgs e)
    {
        _settings.RemoteEnabled = RemoteBox.IsChecked == true;
        if (_settings.RemoteEnabled) StartRemote(showErrors: true);
        else _ = StopRemoteAsync();
        _settings.Save();
        UpdateRemotePanel();
    }

    private async void OnRemoteNewKey(object sender, RoutedEventArgs e)
    {
        _settings.RemoteKey = RemoteAccess.NewKey();
        _settings.Save();
        if (_remoteServer is not null)
        {
            await StopRemoteAsync();
            StartRemote(showErrors: true);
        }
        UpdateRemotePanel();
    }

    private void StartRemote(bool showErrors)
    {
        if (_remoteServer is not null) return;
        if (string.IsNullOrEmpty(_settings.RemoteKey))
        {
            _settings.RemoteKey = RemoteAccess.NewKey();
            _settings.Save();
        }
        var server = new RemoteServer(_remoteHub, _settings.RemoteKey, _settings.RemotePort);
        try
        {
            server.Start();
        }
        catch (SocketException ex)
        {
            _ = server.DisposeAsync();
            _settings.RemoteEnabled = false;
            RemoteBox.IsChecked = false;
            if (showErrors)
            {
                MessageBox.Show(this, $"The phone remote could not start on port {_settings.RemotePort}:\n{ex.Message}\n\n"
                    + "Another program may be using that port. You can set a different RemotePort in settings.json.",
                    "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }
        _remoteServer = server;
        PublishRemote();
    }

    private async Task StopRemoteAsync()
    {
        var server = _remoteServer;
        _remoteServer = null;
        if (server is not null) await server.DisposeAsync();
    }

    /// <summary>Shows the QR code and address while on, or what turning it on does while off.</summary>
    private void UpdateRemotePanel()
    {
        bool on = _remoteServer is not null;
        RemoteButton.Content = on ? "Phone remote ● ▾" : "Phone remote ▾";
        RemoteNewKey.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on)
        {
            RemoteQr.Source = null;
            RemoteQr.Visibility = Visibility.Collapsed;
            RemoteUrl.Visibility = Visibility.Collapsed;
            RemotePhoneText.Text = "";
            RemoteText.Text = "Turn this on, then scan the code with your phone's camera. No app to install, and nothing goes "
                + "to the internet: the phone talks to this computer over your Wi-Fi only.";
            return;
        }

        var addresses = RemoteAccess.LocalAddresses();
        if (addresses.Count == 0)
        {
            RemoteQr.Visibility = Visibility.Collapsed;
            RemoteUrl.Visibility = Visibility.Collapsed;
            RemoteText.Text = "This computer is not on a network right now. Connect it to the same Wi-Fi as your phone.";
        }
        else
        {
            string url = RemoteAccess.PairingUrl(addresses[0], _remoteServer!.Port, _settings.RemoteKey!);
            if (RemoteUrl.Text != url)
            {
                RemoteQr.Source = QrImage(url);
                RemoteUrl.Text = url;
            }
            RemoteQr.Visibility = Visibility.Visible;
            RemoteUrl.Visibility = Visibility.Visible;
            string others = addresses.Count > 1
                ? $" If it doesn't connect, try {string.Join(" or ", addresses.Skip(1).Take(2).Select(a => $"{a}:{_remoteServer.Port}"))} instead."
                : "";
            RemoteText.Text = "Scan with your phone's camera, or type this address on a phone on the same Wi-Fi. "
                + "If Windows asks, allow ScriptPrompter on private networks." + others;
        }

        var seen = _remoteServer!.LastPhoneSeen;
        RemotePhoneText.Text = seen is null
            ? "No phone connected yet."
            : DateTime.UtcNow - seen.Value < TimeSpan.FromSeconds(30)
                ? "Phone connected."
                : $"Phone last seen at {seen.Value.ToLocalTime():t}.";
    }

    private static BitmapImage QrImage(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        byte[] png = new PngByteQRCode(data).GetGraphic(8);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>Sends the phone what the window shows. Cheap: phones are only woken when something changed.</summary>
    private void PublishRemote()
    {
        if (_remoteServer is null) return;
        if (!ReferenceEquals(_remoteDoc, _doc))
        {
            _remoteDoc = _doc;
            _remoteSections = _doc is null ? [] : ScriptNavigator.Sections(_doc);
            _remoteScriptId++;
        }
        _remoteHub.Publish(RemoteSnapshot.Create(
            _doc, _remoteScriptId, _scriptName, _position, _listening || _startWhenReady, _session is not null, _state,
            _settings.LookAheadWords, _settings.FontSize, _remoteSections));
    }

    /// <summary>Each phone button does what its key does in the window.</summary>
    private void OnRemoteCommand(RemoteCommand command)
    {
        if (_remoteServer is null) return; // turned off while the command was on its way
        switch (command.Kind)
        {
            case RemoteCommandKind.Toggle when _doc is not null:
                ToggleListening();
                break;
            case RemoteCommandKind.Start when _doc is not null && !_listening && !_startWhenReady:
                ToggleListening();
                break;
            case RemoteCommandKind.Pause when _listening || _startWhenReady:
                Pause();
                break;
            case RemoteCommandKind.NextLine:
                MoveLines(1);
                break;
            case RemoteCommandKind.PreviousLine:
                MoveLines(-1);
                break;
            case RemoteCommandKind.Forward:
                MoveLines(5);
                break;
            case RemoteCommandKind.Back:
                MoveLines(-5);
                break;
            case RemoteCommandKind.Restart:
                BackToTop(); // same as Home: also starts a fresh rehearsal run
                break;
            case RemoteCommandKind.JumpToLine:
                SeekToLine(command.Line);
                break;
            case RemoteCommandKind.LeadMore:
                ChangeLookAhead(+0.5);
                break;
            case RemoteCommandKind.LeadLess:
                ChangeLookAhead(-0.5);
                break;
            case RemoteCommandKind.TextBigger:
                FontSlider.Value = Math.Min(FontSlider.Maximum, FontSlider.Value + 4);
                break;
            case RemoteCommandKind.TextSmaller:
                FontSlider.Value = Math.Max(FontSlider.Minimum, FontSlider.Value - 4);
                break;
        }
    }
}
