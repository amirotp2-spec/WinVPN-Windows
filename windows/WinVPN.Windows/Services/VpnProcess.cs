using System.IO;
using System.Diagnostics;
using System.Text.Json;
using WinVPN.Windows.Models;

namespace WinVPN.Windows.Services;

public sealed class VpnProcess : IDisposable
{
    private Process? _process;
    public bool IsRunning => _process is { HasExited: false };
    public event Action<string>? Log;

    public async Task StartAsync(Profile profile, CancellationToken cancellationToken = default)
    {
        if (IsRunning) throw new InvalidOperationException("VPN is already running.");
        var baseDir = AppContext.BaseDirectory;
        var core = Path.Combine(baseDir, "sing-box.exe");
        if (!File.Exists(core)) throw new FileNotFoundException("sing-box.exe is missing. Install the complete Windows release package.", core);
        var configPath = Path.Combine(Path.GetTempPath(), "winvpn-" + Guid.NewGuid().ToString("N") + ".json");
        var config = ConfigService.BuildSingBoxConfig(profile.Raw);
        await File.WriteAllTextAsync(configPath, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        var start = new ProcessStartInfo(core, $"run -c \"{configPath}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = baseDir };
        _process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log?.Invoke(e.Data); };
        _process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log?.Invoke(e.Data); };
        _process.Exited += (_, _) => Log?.Invoke("VPN core process exited.");
        if (!_process.Start()) throw new InvalidOperationException("Could not start the VPN core.");
        _process.BeginOutputReadLine(); _process.BeginErrorReadLine();
        await Task.Delay(1200, cancellationToken);
        if (_process.HasExited) throw new InvalidOperationException("sing-box stopped during startup. Check the activity log.");
        Log?.Invoke("sing-box TUN engine started.");
    }

    public void Stop()
    {
        if (_process is null) return;
        try { if (!_process.HasExited) { _process.Kill(true); _process.WaitForExit(4000); } } catch { }
        _process.Dispose(); _process = null;
        Log?.Invoke("VPN disconnected.");
    }
    public void Dispose() => Stop();
}
