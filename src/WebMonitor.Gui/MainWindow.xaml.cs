using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using WebMonitor.Core;

namespace WebMonitor.Gui;

public partial class MainWindow : Window
{
    private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };

    private readonly ConfigStore _store;
    private readonly SettingsViewModel _vm;
    private Process? _serverProcess;
    private readonly DispatcherTimer _statusTimer;
    private readonly StringBuilder _log = new();

    public MainWindow()
    {
        InitializeComponent();
        _store = new ConfigStore();
        _vm = SettingsViewModel.From(_store.LoadOrCreateDefault());
        _vm.ConfigPath = _store.Path;
        _vm.Screens = ScreenItem.GetAll();
        RefreshDeviceList();
        UpdateStreamUrl();
        DataContext = _vm;

        _statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => UpdateServerUi(), Dispatcher);
        _statusTimer.Start();
        UpdateServerUi();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var cfg = _vm.ToConfig();
        _store.Save(cfg);
        _vm.ConfigPath = _store.Path;
        UpdateStreamUrl();
        System.Windows.MessageBox.Show(this, $"Saved to:\n{_store.Path}\n\nRestart the server for settings to take effect.", "WebMonitor", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void StartServer_Click(object sender, RoutedEventArgs e)
    {
        AppendLog("Starting server...");
        var cfg = _vm.ToConfig();
        _store.Save(cfg);
        UpdateStreamUrl();

        var baseDir = AppContext.BaseDirectory;
        var serverExe = Path.Combine(baseDir, "WebMonitor.Server.exe");
        if (!File.Exists(serverExe))
        {
            System.Windows.MessageBox.Show(this, "WebMonitor.Server.exe not found next to the GUI. Build/publish both projects together.", "WebMonitor", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StopServerInternal();

        if (_vm.ToggleVirtualDisplayDevice && !string.IsNullOrWhiteSpace(_vm.VirtualDisplayDeviceInstanceId))
        {
            if (!VirtualDisplayDeviceManager.IsAdministrator())
            {
                System.Windows.MessageBox.Show(this, "Enabling/disabling a display driver requires Administrator privileges.\n\nPlease re-launch WebMonitor as Administrator.", "WebMonitor", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            AppendLog("Enabling virtual display adapter...");
            var code = VirtualDisplayDeviceManager.Enable(_vm.VirtualDisplayDeviceInstanceId);
            AppendLog($"Enable device exit code: {code}");
            RefreshDeviceList();
        }

        var psi = new ProcessStartInfo
        {
            FileName = serverExe,
            Arguments = $"--config \"{_store.Path}\"",
            WorkingDirectory = baseDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        try
        {
            var p = new Process
            {
                StartInfo = psi,
                EnableRaisingEvents = true
            };

            p.OutputDataReceived += (_, args) =>
            {
                if (!string.IsNullOrWhiteSpace(args.Data))
                    AppendLog(args.Data);
            };
            p.ErrorDataReceived += (_, args) =>
            {
                if (!string.IsNullOrWhiteSpace(args.Data))
                    AppendLog(args.Data);
            };
            p.Exited += (_, _) =>
            {
                AppendLog($"Server exited (code {p.ExitCode}).");
                Dispatcher.Invoke(UpdateServerUi);
            };

            if (!p.Start())
            {
                AppendLog("Failed to start server process.");
                return;
            }

            _serverProcess = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            UpdateServerUi();

            Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(250);
                if (_serverProcess is null)
                    return;
                if (_serverProcess.HasExited)
                {
                    AppendLog($"Server exited immediately (code {_serverProcess.ExitCode}).");
                    UpdateServerUi();
                    return;
                }

                await ProbeServerAsync();
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "WebMonitor", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void StopServer_Click(object sender, RoutedEventArgs e)
    {
        AppendLog("Stopping server...");
        StopServerGracefully();

        if (_vm.ToggleVirtualDisplayDevice && !string.IsNullOrWhiteSpace(_vm.VirtualDisplayDeviceInstanceId))
        {
            if (!VirtualDisplayDeviceManager.IsAdministrator())
            {
                AppendLog("Not running as Administrator; cannot disable display adapter.");
                UpdateServerUi();
                return;
            }

            AppendLog("Disabling virtual display adapter...");
            var code = VirtualDisplayDeviceManager.Disable(_vm.VirtualDisplayDeviceInstanceId);
            AppendLog($"Disable device exit code: {code}");
            RefreshDeviceList();
        }

        UpdateServerUi();
    }

    private void StopServerInternal()
    {
        try
        {
            if (_serverProcess is null)
                return;

            if (!_serverProcess.HasExited)
            {
                _serverProcess.Kill(entireProcessTree: true);
                _serverProcess.WaitForExit(2000);
            }
        }
        catch
        {
        }
        finally
        {
            _serverProcess?.Dispose();
            _serverProcess = null;
        }
    }

    private async void StopServerGracefully()
    {
        if (_serverProcess is null)
            return;
        if (_serverProcess.HasExited)
        {
            StopServerInternal();
            return;
        }

        var port = int.TryParse(_vm.Port, out var p) ? p : 8080;
        try
        {
            _ = await Http.PostAsync($"http://127.0.0.1:{port}/api/shutdown", content: null);
        }
        catch
        {
        }

        try
        {
            if (!_serverProcess.WaitForExit(2500))
                StopServerInternal();
            else
                StopServerInternal();
        }
        catch
        {
            StopServerInternal();
        }
    }

    private async Task ProbeServerAsync()
    {
        var port = int.TryParse(_vm.Port, out var p) ? p : 8080;
        var url = $"http://127.0.0.1:{port}/api/info";

        for (var i = 0; i < 8; i++)
        {
            if (_serverProcess is null)
                return;
            if (_serverProcess.HasExited)
                return;

            try
            {
                using var resp = await Http.GetAsync(url);
                if (resp.IsSuccessStatusCode)
                {
                    AppendLog("Server is ready.");
                    return;
                }
            }
            catch
            {
            }

            await Task.Delay(250);
        }

        AppendLog("Server did not respond to /api/info yet.");
    }

    private void OpenStream_Click(object sender, RoutedEventArgs e)
    {
        UpdateStreamUrl();
        if (string.IsNullOrWhiteSpace(_vm.StreamUrl))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _vm.StreamUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "WebMonitor", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshScreens_Click(object sender, RoutedEventArgs e)
    {
        _vm.Screens = ScreenItem.GetAll();
        DataContext = null;
        DataContext = _vm;
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        RefreshDeviceList();
        DataContext = null;
        DataContext = _vm;
    }

    private void EnableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_vm.VirtualDisplayDeviceInstanceId))
        {
            AppendLog("Select a display adapter first.");
            return;
        }

        if (!VirtualDisplayDeviceManager.IsAdministrator())
        {
            System.Windows.MessageBox.Show(this, "Enabling/disabling a display driver requires Administrator privileges.\n\nPlease re-launch WebMonitor as Administrator.", "WebMonitor", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        AppendLog("Enabling selected display adapter...");
        var code = VirtualDisplayDeviceManager.Enable(_vm.VirtualDisplayDeviceInstanceId);
        AppendLog($"Enable device exit code: {code}");
        RefreshDeviceList();
        DataContext = null;
        DataContext = _vm;
    }

    private void DisableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_vm.VirtualDisplayDeviceInstanceId))
        {
            AppendLog("Select a display adapter first.");
            return;
        }

        if (!VirtualDisplayDeviceManager.IsAdministrator())
        {
            System.Windows.MessageBox.Show(this, "Enabling/disabling a display driver requires Administrator privileges.\n\nPlease re-launch WebMonitor as Administrator.", "WebMonitor", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        AppendLog("Disabling selected display adapter...");
        var code = VirtualDisplayDeviceManager.Disable(_vm.VirtualDisplayDeviceInstanceId);
        AppendLog($"Disable device exit code: {code}");
        RefreshDeviceList();
        DataContext = null;
        DataContext = _vm;
    }

    private void RefreshDeviceList()
    {
        var current = _vm.VirtualDisplayDeviceInstanceId;
        _vm.DisplayDevices = (_vm.ShowAllDisplayDrivers
                ? VirtualDisplayDeviceManager.ListDisplayAdapters()
                : VirtualDisplayDeviceManager.ListLikelyVirtualDisplayAdapters())
            .Select(d => new DisplayDeviceItem
            {
                Name = d.Name,
                InstanceId = d.InstanceId,
                Enabled = d.Enabled
            })
            .ToList();

        if (!string.IsNullOrWhiteSpace(current) && _vm.DisplayDevices.All(d => d.InstanceId != current))
            _vm.VirtualDisplayDeviceInstanceId = "";
    }

    private void UpdateStreamUrl()
    {
        var port = int.TryParse(_vm.Port, out var p) ? p : 8080;
        var ip = NetworkInfo.GetLocalIPv4().FirstOrDefault()?.ToString() ?? "127.0.0.1";
        _vm.StreamUrl = $"http://{ip}:{port}/";
    }

    private void UpdateServerUi()
    {
        var running = _serverProcess is not null && !_serverProcess.HasExited;

        StopServerButton.IsEnabled = running;
        StartServerButton.IsEnabled = !running;

        if (running)
        {
            ServerStatusText.Text = $"Server: Running (PID {_serverProcess!.Id})";
            ServerStatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
        }
        else
        {
            ServerStatusText.Text = "Server: Stopped";
            ServerStatusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
        }
    }

    private void AppendLog(string line)
    {
        Dispatcher.Invoke(() =>
        {
            _log.AppendLine(line);
            if (_log.Length > 20000)
            {
                var s = _log.ToString();
                var keep = s[^15000..];
                _log.Clear();
                _log.Append(keep);
            }

            LogTextBox.Text = _log.ToString();
            LogTextBox.ScrollToEnd();
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        StopServerInternal();
        base.OnClosed(e);
    }
}
