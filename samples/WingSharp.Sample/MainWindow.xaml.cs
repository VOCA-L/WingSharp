using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wing.Theme;
using WingCom.Eth;
using WingCom.Core;
using WingCom.Core.Codecs;

namespace WingSharp.Sample;

public partial class MainWindow : Window
{
    private const int MaxLogLines = 2000;
    private readonly ObservableCollection<LogEntry> _log = [];
    private readonly ObservableCollection<string> _sessions = [];
    // 워커 스레드에서 들어온 로그를 모아 두었다가 UI 스레드에서 100ms 마다 한꺼번에 반영한다.
    private readonly ConcurrentQueue<LogEntry> _pendingLog = new();
    private readonly DispatcherTimer _uiTimer;
    private readonly string? _screenshotDir;
    private EthRunner? _runner;
    private volatile bool _sessionsDirty;

    public MainWindow(string? screenshotDir = null)
    {
        InitializeComponent();
        _screenshotDir = screenshotDir;
        LogList.ItemsSource = _log;
        SessionList.ItemsSource = _sessions;
        UdsPathBox.Text = Path.Combine(Path.GetTempPath(), "wingsharp.sock");
        ViewHex.Checked += (_, _) => RefreshLogView();
        ViewText.Checked += (_, _) => RefreshLogView();

        _uiTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => FlushUi(), Dispatcher);
        _uiTimer.Start();
        UpdateConfigUi();

        Loaded += async (_, _) => { if (_screenshotDir is not null) await RunScreenshotDemoAsync(_screenshotDir); };
        Closing += async (_, _) => { if (_runner is not null) await _runner.DisposeAsync(); };
    }

    // ---------------- 테마 ----------------

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) WingTheme.SetDarkMode(ModeDark.IsChecked == true);
    }

    // ---------------- 화면 전환 ----------------

    private void Page_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        ThemeView.Visibility = PageTheme.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        EthView.Visibility = PageEth.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SerialView.Visibility = PageSerial.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- 설정 ----------------

    private string Protocol => ProtoUdp.IsChecked == true ? "UDP" : ProtoUds.IsChecked == true ? "UDS" : "TCP";
    private bool IsServerRole => RoleServer.IsChecked == true;

    private void Config_Changed(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) UpdateConfigUi();
    }

    private void UpdateConfigUi()
    {
        bool uds = Protocol == "UDS";
        IpPanel.Visibility = uds ? Visibility.Collapsed : Visibility.Visible;
        UdsPanel.Visibility = uds ? Visibility.Visible : Visibility.Collapsed;
        CodecPanel.Visibility = Protocol == "UDP" ? Visibility.Collapsed : Visibility.Visible;
        HostLabel.Text = IsServerRole ? "바인딩 주소" : "상대 주소";
        if (IsServerRole && HostBox.Text == "127.0.0.1") HostBox.Text = "0.0.0.0";
        if (!IsServerRole && HostBox.Text == "0.0.0.0") HostBox.Text = "127.0.0.1";
        EchoSwitch.IsEnabled = IsServerRole;
        ReconnectSwitch.IsEnabled = !IsServerRole && Protocol != "UDP";
        ModeBadge.Text = $"{Protocol} {(IsServerRole ? "서버" : "클라이언트")}";
    }

    private IFrameCodec SelectedCodec =>
        CodecRaw.IsChecked == true ? RawCodec.Instance
        : CodecStx.IsChecked == true ? StartEndCodec.StxEtx
        : CodecLen.IsChecked == true ? new LengthPrefixCodec(2)
        : DelimiterCodec.CrLf;

    // ---------------- 시작 / 중지 ----------------

    private async void StartButton_Click(object sender, RoutedEventArgs e) => await StartAsync();

    private async Task StartAsync()
    {
        try
        {
            if (!int.TryParse(PortBox.Text, out int port) || port is < 0 or > 65535) throw new FormatException("포트 번호가 올바르지 않습니다.");
            if (!int.TryParse(WorkersBox.Text, out int workers) || workers < 1) throw new FormatException("워커 수는 1 이상이어야 합니다.");
            if (IsServerRole && Protocol != "UDS" && !IPAddress.TryParse(HostBox.Text, out _)) throw new FormatException("바인딩 주소는 IP 여야 합니다.");

            var options = new EthOptions
            {
                Codec = SelectedCodec,
                WorkerCount = workers,
                AutoReconnect = ReconnectSwitch.IsChecked == true,
            };
            _runner = new EthRunner(Protocol, IsServerRole, HostBox.Text.Trim(), port, UdsPathBox.Text.Trim(), options, EchoSwitch.IsChecked == true);
            _runner.Log += (kind, peer, data, text) => _pendingLog.Enqueue(new LogEntry(DateTime.Now, kind, peer, text, data));
            _runner.SessionsChanged += () => _sessionsDirty = true;
            SetRunningUi(true);
            await _runner.StartAsync();
        }
        catch (Exception ex)
        {
            AddLog(new LogEntry(DateTime.Now, LogKind.Err, "시작", ex.Message, null));
            if (_runner is not null) await _runner.DisposeAsync();
            _runner = null;
            SetRunningUi(false);
        }
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_runner is null) return;
        var runner = _runner;
        _runner = null;
        await runner.DisposeAsync();
        AddLog(new LogEntry(DateTime.Now, LogKind.Sys, runner.Describe(), "중지", null));
        _sessions.Clear();
        SetRunningUi(false);
    }

    private void SetRunningUi(bool running)
    {
        StartButton.IsEnabled = !running;
        StopButton.IsEnabled = running;
        foreach (var c in new Control[] { ProtoTcp, ProtoUdp, ProtoUds, RoleServer, RoleClient, HostBox, PortBox, UdsPathBox, WorkersBox, EchoSwitch, ReconnectSwitch, CodecRaw, CodecCrLf, CodecStx, CodecLen })
            c.IsEnabled = !running;
        if (!running) UpdateConfigUi();
        SessionHint.Text = running && _runner?.IsServer == true ? "실시간" : "서버 모드에서 표시";
    }

    // ---------------- 송신 ----------------

    private async void SendButton_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async void SendBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SendAsync();
    }

    private async Task SendAsync()
    {
        if (_runner is null)
        {
            AddLog(new LogEntry(DateTime.Now, LogKind.Err, "송신", "먼저 시작하세요.", null));
            return;
        }
        try
        {
            var data = SendHex.IsChecked == true ? HexUtil.FromHex(SendBox.Text) : Encoding.UTF8.GetBytes(SendBox.Text);
            await _runner.SendAsync(data);
        }
        catch (Exception ex)
        {
            AddLog(new LogEntry(DateTime.Now, LogKind.Err, "송신", ex.Message, null));
        }
    }

    // ---------------- 로그 / 상태 갱신 ----------------

    private bool ShowHex => ViewHex.IsChecked == true;

    private void AddLog(LogEntry entry)
    {
        _log.Add(entry.Render(ShowHex));
        while (_log.Count > MaxLogLines) _log.RemoveAt(0);
    }

    private void FlushUi()
    {
        bool added = false;
        int budget = 500;
        while (budget-- > 0 && _pendingLog.TryDequeue(out var entry))
        {
            _log.Add(entry.Render(ShowHex));
            added = true;
        }
        if (added)
        {
            while (_log.Count > MaxLogLines) _log.RemoveAt(0);
            LogList.ScrollIntoView(_log[^1]);
        }
        LogCount.Text = _log.Count.ToString("N0");

        var runner = _runner;
        if (_sessionsDirty && runner is not null)
        {
            _sessionsDirty = false;
            _sessions.Clear();
            foreach (var s in runner.Sessions) _sessions.Add(s);
        }
        StatState.Value = runner?.Status switch { null => "대기", "Connected" => "연결됨", "Reconnecting" => "재연결", "Connecting" => "연결 중", "Disconnected" => "끊김", var s => s };
        StatSessions.Value = (runner?.SessionCount ?? 0).ToString("N0");
        StatRx.Value = (runner?.Received ?? 0).ToString("N0");
        StatTx.Value = (runner?.Sent ?? 0).ToString("N0");
        StatQueue.Value = (runner?.Pending ?? 0).ToString("N0");
        StatusDot.Fill = runner?.IsRunning == true ? Brushes.LightGreen : new SolidColorBrush(Color.FromRgb(0x7D, 0xD3, 0xFC));
    }

    private void RefreshLogView()
    {
        if (!IsInitialized) return;
        for (int i = 0; i < _log.Count; i++) _log[i] = _log[i].Render(ShowHex);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => _log.Clear();

    // ---------------- CI 스크린샷 ----------------

    /// <summary>TCP 서버를 열고 가상의 장비 클라이언트 3개가 데이터를 보내는 장면을 만든 뒤 테마별로 PNG 를 저장합니다.</summary>
    private async Task RunScreenshotDemoAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        try
        {
            HostBox.Text = "127.0.0.1";
            PortBox.Text = "15000";
            await StartAsync();

            var clients = new List<WingTcpClient>();
            for (int i = 1; i <= 3; i++)
            {
                var c = new WingTcpClient("127.0.0.1", 15000, new EthOptions { Codec = DelimiterCodec.CrLf });
                await c.ConnectAsync();
                clients.Add(c);
            }
            string[] samples = ["HELLO WING", "TEMP=23.4;HUM=41", "STATUS OK", "안녕하세요 WingSharp", "PING 0001"];
            for (int i = 0; i < 12; i++)
            {
                await clients[i % 3].SendAsync(Encoding.UTF8.GetBytes(samples[i % samples.Length]));
                await Task.Delay(40);
            }
            await Task.Delay(500);
            FlushUi();

            // 테마 화면
            PageTheme.IsChecked = true;
            await Capture(dir, "01-dark-theme.png", true);
            await Capture(dir, "02-light-theme.png", false);

            // 이더넷 화면
            PageEth.IsChecked = true;
            await Capture(dir, "03-dark-ethernet.png", true);
            await Capture(dir, "04-light-ethernet.png", false);
            ViewHex.IsChecked = true;
            await Capture(dir, "05-dark-ethernet-hex.png", true);

            // 시리얼 화면 (가상 케이블 + 가상 장비)
            PageSerial.IsChecked = true;
            await SerialView.OpenAsync();
            foreach (var cmd in new[] { "*IDN?", "TEMP?", "START", "TEMP?" })
            {
                await SerialView.SendAsync(cmd, false);
                await Task.Delay(120);
            }
            await Task.Delay(400);
            await Capture(dir, "06-dark-serial.png", true);
            await Capture(dir, "07-light-serial.png", false);

            foreach (var c in clients) await c.DisposeAsync();
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(dir, "error.txt"), ex.ToString());
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }

    private async Task Capture(string dir, string file, bool dark)
    {
        (dark ? ModeDark : ModeLight).IsChecked = true;
        WingTheme.SetDarkMode(dark);
        await Task.Delay(250);   // 로그 타이머(100ms) 반영
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Root.UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(Root);
        var bmp = new RenderTargetBitmap((int)(Root.ActualWidth * dpi.DpiScaleX), (int)(Root.ActualHeight * dpi.DpiScaleY),
                                         dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(Root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        await using var fs = File.Create(Path.Combine(dir, file));
        encoder.Save(fs);
    }
}
