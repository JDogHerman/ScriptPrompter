using System.Globalization;
using System.Windows;
using ScriptPrompter.Core.Osc;

namespace ScriptPrompter.App;

/// <summary>
/// Show control: OSC messages to QLab or a desk as the speaker moves through the script, off until
/// the speaker turns it on, and only ever sent to this computer or the local network. What to send
/// is decided in Core (<see cref="OscFeed"/>); this only routes the window's state to it.
/// </summary>
public partial class MainWindow
{
    private OscFeed _oscFeed = new();
    private OscSender? _oscSender;
    private string? _oscError;

    private void InitOsc()
    {
        OscBox.IsChecked = _settings.OscEnabled;
        OscHostBox.Text = _settings.OscHost;
        OscPortBox.Text = _settings.OscPort.ToString(CultureInfo.InvariantCulture);
        OscPrefixBox.Text = _settings.OscPrefix;
        OscPopup.Opened += (_, _) => UpdateOscPanel();
        if (_settings.OscEnabled) StartOsc();
        UpdateOscPanel();
    }

    private void OnOscToggled(object sender, RoutedEventArgs e)
    {
        ReadOscFields();
        _settings.OscEnabled = OscBox.IsChecked == true;
        if (_settings.OscEnabled) StartOsc();
        else StopOsc();
        _settings.Save();
        UpdateOscPanel();
    }

    private void OnOscSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (!ReadOscFields()) return;
        _settings.Save();
        if (_settings.OscEnabled)
        {
            StopOsc();
            StartOsc();
        }
        UpdateOscPanel();
    }

    /// <summary>Copies the text boxes into the settings; true when anything changed.</summary>
    private bool ReadOscFields()
    {
        string host = OscHostBox.Text.Trim();
        string prefix = OscFeed.NormalizePrefix(OscPrefixBox.Text);
        int port = int.TryParse(OscPortBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : _settings.OscPort;
        OscPortBox.Text = port.ToString(CultureInfo.InvariantCulture);
        OscPrefixBox.Text = prefix;
        bool changed = host != _settings.OscHost || port != _settings.OscPort || prefix != _settings.OscPrefix;
        _settings.OscHost = host;
        _settings.OscPort = port;
        _settings.OscPrefix = prefix;
        return changed;
    }

    private void StartOsc()
    {
        StopOsc();
        _oscSender = OscSender.Create(_settings.OscHost, _settings.OscPort, out _oscError);
        _oscFeed = new OscFeed(_settings.OscPrefix);
        PublishOsc(fromTracking: false); // sends the full current state
    }

    private void StopOsc()
    {
        _oscSender?.Dispose();
        _oscSender = null;
    }

    /// <summary>Sends what changed since the last call. Cheap when nothing did.</summary>
    private void PublishOsc(bool fromTracking)
    {
        if (_oscSender is null) return;
        var messages = _oscFeed.Update(_doc, _position, _listening, _state, fromTracking);
        if (messages.Count == 0) return;
        _oscSender.Send(messages);
        if (OscPopup.IsOpen) UpdateOscPanel();
    }

    private void UpdateOscPanel()
    {
        bool on = _oscSender is not null;
        OscButton.Content = on ? "Show control ● ▾" : "Show control ▾";
        if (_settings.OscEnabled && !on)
        {
            OscText.Text = _oscError ?? "Not sending.";
            OscLastText.Text = "";
            return;
        }
        if (!on)
        {
            OscText.Text = "Sends OSC to QLab or a lighting or sound desk as you speak: the line and word you are on, "
                + "start and pause, and whether it is following. Put [CUE 12] in the script to start QLab cue 12 when you "
                + "reach it, or [OSC /address 1 \"text\"] to send any message. Sent only on this computer or your local network.";
            OscLastText.Text = "";
            return;
        }
        int cues = _oscFeed.Cues.Count;
        OscText.Text = $"Sending to {_oscSender!.Target}. "
            + (cues == 0 ? "No [CUE …] markers in this script." : cues == 1 ? "1 cue marker in this script." : $"{cues} cue markers in this script.");
        OscLastText.Text = _oscSender.LastError is { } error
            ? $"Last send failed: {error}"
            : _oscSender.LastSent is { } last ? $"Last sent: {last}" : "Nothing sent yet.";
    }
}
