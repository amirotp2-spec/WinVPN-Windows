using System.Collections.ObjectModel;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WinVPN.Windows.Models;
using WinVPN.Windows.Services;
using System.IO;
namespace WinVPN.Windows;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Profile> _profiles = new();
    private readonly VpnProcess _vpn = new();
    private bool _connected;
    private static readonly string StorePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinVPN", "profiles.json");

    public MainWindow()
    {
        InitializeComponent();
        ProfilesBox.ItemsSource = _profiles;
        _vpn.Log += AddLog;
        LoadProfiles();
        if (_profiles.Count > 0) ProfilesBox.SelectedIndex = 0;
        AddLog("Win VPN Windows edition initialized.");
        AddLog("TUN mode requires administrator privileges and the bundled sing-box / Wintun runtime.");
    }

    private void LoadProfiles()
    {
        try
        {
            if (!File.Exists(StorePath)) return;
            var items = JsonSerializer.Deserialize<List<Profile>>(File.ReadAllText(StorePath)) ?? new();
            foreach (var p in items) _profiles.Add(p);
        }
        catch (Exception ex) { AddLog("Could not load saved profiles: " + ex.Message); }
    }

    private void SaveProfiles()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, JsonSerializer.Serialize(_profiles.ToList(), new JsonSerializerOptions { WriteIndented = true }));
    }

    private void AddLog(string message)
    {
        Dispatcher.Invoke(() => { LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}"); LogBox.ScrollToEnd(); });
    }

    private void Import_Click(object sender, RoutedEventArgs e) => AddInput();
    private void Paste_Click(object sender, RoutedEventArgs e) => AddInput();

    private void AddInput()
    {
        var input = InputBox.Text.Trim();
        if (input.Length == 0) { MessageBox.Show("Paste a configuration or subscription URL first.", "Win VPN"); return; }
        var added = ConfigService.ParseSubscription(input);
        if (added.Count == 0)
        {
            try { added.Add(ConfigService.Parse(input)); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Import failed", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        }
        var count = 0;
        foreach (var p in added) if (!_profiles.Any(x => x.Raw == p.Raw)) { _profiles.Add(p); count++; }
        SaveProfiles();
        if (ProfilesBox.SelectedIndex < 0 && _profiles.Count > 0) ProfilesBox.SelectedIndex = 0;
        InputBox.Clear();
        AddLog($"Imported {count} configuration(s).");
    }

    private async void Subscription_Click(object sender, RoutedEventArgs e)
    {
        var url = InputBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        { MessageBox.Show("Paste an http:// or https:// subscription URL into the box.", "Subscription"); return; }
        try
        {
            AddLog("Downloading subscription...");
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("WinVPN/3.0 Windows");
            var text = await client.GetStringAsync(uri);
            var parsed = ConfigService.ParseSubscription(text);
            var count = 0;
            foreach (var p in parsed) if (!_profiles.Any(x => x.Raw == p.Raw)) { _profiles.Add(p); count++; }
            SaveProfiles(); AddLog($"Subscription processed: {count} new profile(s).");
            MessageBox.Show($"Imported {count} new profile(s).", "Subscription");
        }
        catch (Exception ex) { AddLog("Subscription error: " + ex.Message); MessageBox.Show(ex.Message, "Subscription failed"); }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesBox.SelectedItem is not Profile p) return;
        if (_connected) { MessageBox.Show("Disconnect before removing a profile."); return; }
        _profiles.Remove(p); SaveProfiles(); AddLog("Profile removed.");
    }

    private void ProfilesBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfilesBox.SelectedItem is Profile p) DetailText.Text = p.Name + " • " + p.Type;
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_connected)
        {
            _vpn.Stop(); _connected = false; ConnectButton.Content = "CONNECT"; StatusText.Text = "DISCONNECTED"; StatusOrb.Background = System.Windows.Media.Brushes.DarkSlateGray; DetailText.Text = "VPN disconnected"; return;
        }
        if (ProfilesBox.SelectedItem is not Profile profile) { MessageBox.Show("Import and select a profile first."); return; }
        ConnectButton.IsEnabled = false; StatusText.Text = "CONNECTING"; DetailText.Text = "Starting system TUN...";
        try
        {
            await _vpn.StartAsync(profile);
            _connected = true; StatusText.Text = "CONNECTED"; DetailText.Text = profile.Name; StatusOrb.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 75, 69)); ConnectButton.Content = "DISCONNECT";
        }
        catch (Exception ex)
        {
            StatusText.Text = "ERROR"; DetailText.Text = ex.Message; AddLog("Connection failed: " + ex.Message); MessageBox.Show(ex.Message, "Win VPN connection error", MessageBoxButton.OK, MessageBoxImage.Error);
            _vpn.Stop();
        }
        finally { ConnectButton.IsEnabled = true; }
    }

    protected override void OnClosed(EventArgs e) { _vpn.Dispose(); base.OnClosed(e); }
}
