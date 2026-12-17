using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO.Ports;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WingCom.Core;
using WingCom.Core.Codecs;
using WingCom.Serial;

namespace WingSharp.Sample;

/// <summary>
/// WingCom.Serial 예제. 실제 COM 포트를 열거나, 장비가 없으면 "가상 케이블" 을 골라
/// 반대편에서 가상 장비가 응답하는 모습을 볼 수 있습니다.
/// </summary>
public partial class SerialPage : UserControl
{
    private const string LoopbackItem = "가상 케이블 (장비 없이 시험)";
    private const int MaxLogLines = 2000;

    private readonly ObservableCollection<LogEntry> _log = [];
    private readonly ConcurrentQueue<LogEntry> _pendingLog = new();
    private WingSerialPort? _port;
    private WingSerialPort? _device;   // 가상 케이블 반대편 (가상 장비)

    public SerialPage()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;
        foreach (var b in new[] { 9600, 19200, 38400, 57600, 115200, 230400, 460800, 921600 }) BaudCombo.Items.Add(b);
        BaudCombo.SelectedItem = 115200;
        foreach (var f in new[] { "8N1", "8E1", "8O1", "7E1", "8N2" }) FormatCombo.Items.Add(f);
        FormatCombo.SelectedIndex = 0;
        RefreshPorts();
        ViewHex.Checked += (_, _) => RefreshLogView();
        ViewText.Checked += (_, _) => RefreshLogView();

        // 워커 스레드에서 들어온 로그를 모았다가 100ms 마다 화면에 반영
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => FlushUi(), Dispatcher);
        timer.Start();
        Unloaded += async (_, _) => await CloseAsync();
    }

    // ---------------- 설정 ----------------

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshPorts();

    private void RefreshPorts()
    {
        var current = PortCombo.SelectedItem as string;
        PortCombo.Items.Clear();
        PortCombo.Items.Add(LoopbackItem);
        foreach (var name in WingSerialPort.GetPortNames()) PortCombo.Items.Add(name);
        PortCombo.SelectedItem = current is not null && PortCombo.Items.Contains(current) ? current : PortCombo.Items[0];
    }

    private bool IsLoopback => PortCombo.SelectedItem as string == LoopbackItem;

    private IFrameCodec SelectedCodec =>
        CodecRaw.IsChecked == true ? RawCodec.Instance
        : CodecStx.IsChecked == true ? StartEndCodec.StxEtx
        : CodecLen.IsChecked == true ? new LengthPrefixCodec(2)
        : DelimiterCodec.CrLf;

    private SerialOptions BuildOptions(string portName)
    {
        if (!int.TryParse(WorkersBox.Text, out int workers) || workers < 1) throw new FormatException("워커 수는 1 이상이어야 합니다.");
        var fmt = (string)FormatCombo.SelectedItem;
        return new SerialOptions
        {
            PortName = portName,
            BaudRate = (int)BaudCombo.SelectedItem,
            DataBits = fmt[0] - '0',
            Parity = fmt[1] switch { 'E' => Parity.Even, 'O' => Parity.Odd, _ => Parity.None },
            StopBits = fmt[2] == '2' ? StopBits.Two : StopBits.One,
            Codec = SelectedCodec,
            WorkerCount = workers,
            AutoReopen = ReopenSwitch.IsChecked == true,
        };
    }

    // ---------------- 열기 / 닫기 ----------------

    private async void Open_Click(object sender, RoutedEventArgs e) => await OpenAsync();

    /// <summary>스크린샷·데모용으로도 쓰므로 internal.</summary>
    internal async Task OpenAsync()
    {
        try
        {
            if (IsLoopback)
            {
                // 가상 케이블: A = 이 화면, B = 가상 장비
                var options = BuildOptions("LOOP-A");
                options.AutoReopen = false;
                var deviceOptions = BuildOptions("LOOP-B");
                deviceOptions.AutoReopen = false;
                (_port, _device) = WingSerialPort.CreateLoopbackPair(options, deviceOptions);
                if (DeviceSwitch.IsChecked == true)
                {
                    _device.MessageHandler = async m =>
                    {
                        // 가상 장비: 받은 명령에 응답
                        var cmd = m.Message.GetString().Trim();
                        var reply = cmd switch
                        {
                            "*IDN?" => "WINGSHARP,VIRTUAL-DEVICE,0001,1.0",
                            "TEMP?" => $"TEMP={20 + Random.Shared.NextDouble() * 5:0.0}",
                            _ => "ACK " + cmd,
                        };
                        await Task.Delay(30);
                        await m.ReplyAsync(Encoding.UTF8.GetBytes(reply));
                    };
                }
                await _device.OpenAsync();
            }
            else
            {
                _port = new WingSerialPort(BuildOptions((string)PortCombo.SelectedItem));
            }

            var port = _port;
            port.StateChanged += (_, ev) => Dispatcher.BeginInvoke(() => ShowState(ev.State));
            port.Error += (_, ev) => _pendingLog.Enqueue(new LogEntry(DateTime.Now, LogKind.Err, ev.Context, ev.Exception.Message, null));
            port.MessageReceived += (_, ev) => _pendingLog.Enqueue(new LogEntry(DateTime.Now, LogKind.Rx, port.PortName, "", ev.Message.Data));

            SetRunningUi(true);
            bool opened = await port.OpenAsync();
            AddLog(new LogEntry(DateTime.Now, LogKind.Sys, port.PortName, opened ? $"열림 · {port.Options}" : "열기 실패, 다시 시도하는 중", null));
        }
        catch (Exception ex)
        {
            AddLog(new LogEntry(DateTime.Now, LogKind.Err, "열기", ex.Message, null));
            await CloseAsync();
        }
    }

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        var name = _port?.PortName ?? "";
        await CloseAsync();
        AddLog(new LogEntry(DateTime.Now, LogKind.Sys, name, "닫힘", null));
    }

    private async Task CloseAsync()
    {
        var port = Interlocked.Exchange(ref _port, null);
        var device = Interlocked.Exchange(ref _device, null);
        if (port is not null) await port.DisposeAsync();
        if (device is not null) await device.DisposeAsync();
        SetRunningUi(false);
        ShowState(SerialPortState.Closed);
    }

    private void SetRunningUi(bool running)
    {
        OpenButton.IsEnabled = !running;
        CloseButton.IsEnabled = running;
        foreach (var c in new Control[] { PortCombo, BaudCombo, FormatCombo, WorkersBox, ReopenSwitch, DeviceSwitch, CodecRaw, CodecCrLf, CodecStx, CodecLen })
            c.IsEnabled = !running;
    }

    // 포트 상태를 장비 상태 버튼 스타일로 표시: 열림 = 정상, 다시 여는 중 = 고장, 닫힘 = 미연동
    private void ShowState(SerialPortState state)
    {
        (StateButton.Content, var key) = state switch
        {
            SerialPortState.Open => ("열림", "Wing.StatusNormal"),
            SerialPortState.Reopening => ("다시 여는 중", "Wing.StatusFault"),
            SerialPortState.Opening => ("여는 중", "Wing.StatusExcluded"),
            _ => ("닫힘", "Wing.StatusOffline"),
        };
        StateButton.Style = (Style)FindResource(key);
    }

    // ---------------- 송신 ----------------

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync(SendBox.Text, SendHex.IsChecked == true);

    private async void SendBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SendAsync(SendBox.Text, SendHex.IsChecked == true);
    }

    internal async Task SendAsync(string text, bool hex)
    {
        var port = _port;
        if (port is null)
        {
            AddLog(new LogEntry(DateTime.Now, LogKind.Err, "송신", "먼저 포트를 여세요.", null));
            return;
        }
        try
        {
            var data = hex ? HexUtil.FromHex(text) : Encoding.UTF8.GetBytes(text);
            await port.SendAsync(data);
            AddLog(new LogEntry(DateTime.Now, LogKind.Tx, port.PortName, "", data).Render(ViewHex.IsChecked == true));
        }
        catch (Exception ex)
        {
            AddLog(new LogEntry(DateTime.Now, LogKind.Err, "송신", ex.Message, null));
        }
    }

    // ---------------- 로그 ----------------

    private void AddLog(LogEntry entry)
    {
        _log.Add(entry.Render(ViewHex.IsChecked == true));
        while (_log.Count > MaxLogLines) _log.RemoveAt(0);
        LogList.ScrollIntoView(_log[^1]);
    }

    private void FlushUi()
    {
        int budget = 500;
        while (budget-- > 0 && _pendingLog.TryDequeue(out var entry)) AddLog(entry);
        LogCount.Text = _log.Count.ToString("N0");
        var port = _port;
        RxText.Text = (port?.MessagesReceived ?? 0).ToString("N0");
        TxText.Text = (port?.MessagesSent ?? 0).ToString("N0");
        RxBytesText.Text = (port?.BytesReceived ?? 0).ToString("N0");
        PendingText.Text = (port?.PendingMessages ?? 0).ToString("N0");
    }

    private void RefreshLogView()
    {
        if (!IsInitialized) return;
        bool hex = ViewHex.IsChecked == true;
        for (int i = 0; i < _log.Count; i++) _log[i] = _log[i].Render(hex);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => _log.Clear();
}
