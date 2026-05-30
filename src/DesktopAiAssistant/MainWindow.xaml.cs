using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DesktopAiAssistant.Models;
using DesktopAiAssistant.Services;

namespace DesktopAiAssistant;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly StartupService _startupService = new();
    private ChatWindow? _chatWindow;
    private Point _mouseDownScreenPoint;
    private double _dragStartLeft;
    private double _dragStartTop;
    private DateTimeOffset _lastOpenRequest = DateTimeOffset.MinValue;
    private bool _mouseIsDown;
    private bool _dragged;
    private AppSettings _settings = new();
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Show();
        Activate();
        App.Log("MainWindow loaded.");
        _ = LoadPositionAsync();
    }

    private void FloatingBall_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        App.Log("Floating ball left down.");
        _dragged = false;
        _mouseIsDown = true;
        _mouseDownScreenPoint = GetScreenPointInDips(e.GetPosition(this));
        _dragStartLeft = Left;
        _dragStartTop = Top;
        FloatingBallRoot.CaptureMouse();
        e.Handled = true;
    }

    private void FloatingBall_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_mouseIsDown || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPoint = GetScreenPointInDips(e.GetPosition(this));
        var deltaX = currentPoint.X - _mouseDownScreenPoint.X;
        var deltaY = currentPoint.Y - _mouseDownScreenPoint.Y;

        if (!_dragged && Math.Abs(deltaX) <= 4 && Math.Abs(deltaY) <= 4)
        {
            return;
        }

        _dragged = true;
        Left = _dragStartLeft + deltaX;
        Top = _dragStartTop + deltaY;
        KeepInsideWorkArea();

        e.Handled = true;
    }

    private void FloatingBall_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        App.Log("Floating ball left up.");
        _mouseIsDown = false;
        if (FloatingBallRoot.IsMouseCaptured)
        {
            FloatingBallRoot.ReleaseMouseCapture();
        }

        var upPoint = GetScreenPointInDips(e.GetPosition(this));
        var movedFarEnough = Math.Abs(upPoint.X - _mouseDownScreenPoint.X) > 4 ||
                             Math.Abs(upPoint.Y - _mouseDownScreenPoint.Y) > 4;

        if (_dragged || movedFarEnough)
        {
            App.Log($"Floating ball dragged to {Left},{Top}.");
            _ = _settingsService.SaveFloatingBallPositionAsync(Left, Top);
        }

        if (!_dragged && !movedFarEnough)
        {
            App.Log("Floating ball click detected.");
            ShowChatWindow();
        }

        e.Handled = true;
    }

    private void FloatingBall_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        ShowContextMenu();
        e.Handled = true;
    }

    private void ShowContextMenu()
    {
        var menu = new ContextMenu { PlacementTarget = this };

        var openItem = new MenuItem { Header = "打开对话" };
        openItem.Click += (_, _) => ShowChatWindow();

        var settingsItem = new MenuItem { Header = "设置" };
        settingsItem.Click += async (_, _) => await OpenSettingsAsync();

        var languageItem = new MenuItem { Header = "切换语言" };
        languageItem.Click += async (_, _) =>
        {
            ShowChatWindow();
            if (_chatWindow is not null)
            {
                await _chatWindow.ToggleLanguageFromShellAsync();
            }
        };

        var attachmentItem = new MenuItem { Header = "添加附件" };
        attachmentItem.Click += async (_, _) =>
        {
            ShowChatWindow();
            if (_chatWindow is not null)
            {
                await _chatWindow.AddAttachmentsFromShellAsync();
            }
        };

        var startupItem = new MenuItem
        {
            Header = "开机自启动",
            IsCheckable = true,
            IsChecked = _startupService.IsEnabled()
        };
        startupItem.Click += (_, _) => _startupService.SetEnabled(startupItem.IsChecked);

        var exitItem = new MenuItem { Header = "退出" };
        exitItem.Click += (_, _) => Application.Current.Shutdown();

        menu.Items.Add(openItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(languageItem);
        menu.Items.Add(attachmentItem);
        menu.Items.Add(startupItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(exitItem);
        menu.IsOpen = true;
    }

    private async Task OpenSettingsAsync()
    {
        _settings = await _settingsService.GetSettingsAsync();
        var dialog = new SettingsWindow(
            _settings,
            _settings.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            _settings = dialog.Settings;
            await _settingsService.SaveSettingsAsync(_settings);
        }
    }

    private async Task LoadPositionAsync()
    {
        try
        {
            _settings = await _settingsService.GetSettingsAsync();
            var fallbackLeft = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
            var fallbackTop = SystemParameters.WorkArea.Top + (SystemParameters.WorkArea.Height - Height) / 2;
            Left = IsUsableCoordinate(_settings.FloatingBallLeft) ? _settings.FloatingBallLeft : fallbackLeft;
            Top = IsUsableCoordinate(_settings.FloatingBallTop) ? _settings.FloatingBallTop : fallbackTop;
            KeepInsideWorkArea();
            App.Log($"Floating ball positioned at {Left},{Top}.");
        }
        catch (Exception ex)
        {
            Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
            Top = SystemParameters.WorkArea.Top + (SystemParameters.WorkArea.Height - Height) / 2;
            App.Log("Failed to load floating ball position: " + ex);
        }
    }

    private void KeepInsideWorkArea()
    {
        Left = Math.Clamp(Left, SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Right - Width);
        Top = Math.Clamp(Top, SystemParameters.WorkArea.Top, SystemParameters.WorkArea.Bottom - Height);
    }

    private static bool IsUsableCoordinate(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value) && value > -10000 && value < 10000;
    }

    private void ShowChatWindow()
    {
        var chatWindow = GetOrCreateChatWindow();
        var now = DateTimeOffset.UtcNow;
        if (chatWindow.IsVisible && now - _lastOpenRequest < TimeSpan.FromMilliseconds(350))
        {
            FocusChatWindow(chatWindow);
            return;
        }

        _lastOpenRequest = now;
        if (!chatWindow.IsVisible)
        {
            PositionChatWindow();
        }

        try
        {
            if (!chatWindow.IsVisible)
            {
                chatWindow.Show();
            }

            FocusChatWindow(chatWindow);
            App.Log("ChatWindow shown.");
        }
        catch (InvalidOperationException ex)
        {
            App.Log("ChatWindow instance was not reusable, recreating: " + ex.Message);
            _chatWindow = null;
            chatWindow = GetOrCreateChatWindow();
            PositionChatWindow();
            chatWindow.Show();
            FocusChatWindow(chatWindow);
            App.Log("ChatWindow recreated and shown.");
        }
    }

    private static void FocusChatWindow(ChatWindow chatWindow)
    {
        if (chatWindow.WindowState == WindowState.Minimized)
        {
            chatWindow.WindowState = WindowState.Normal;
        }

        chatWindow.Show();
        chatWindow.Activate();

        // Re-apply Topmost to reliably bring the borderless window above other apps.
        chatWindow.Topmost = false;
        chatWindow.Topmost = true;
        chatWindow.Focus();
        BringChatWindowToFront(chatWindow);
        chatWindow.Dispatcher.BeginInvoke(
            () => BringChatWindowToFront(chatWindow),
            DispatcherPriority.ApplicationIdle);
    }

    private ChatWindow GetOrCreateChatWindow()
    {
        if (_chatWindow is not null)
        {
            return _chatWindow;
        }

        _chatWindow = new ChatWindow();
        _chatWindow.Owner = this;
        _chatWindow.Closed += (_, _) =>
        {
            _chatWindow = null;
            App.Log("ChatWindow closed and released.");
        };
        return _chatWindow;
    }

    private void PositionChatWindow()
    {
        if (_chatWindow is null)
        {
            return;
        }

        var workArea = SystemParameters.WorkArea;
        var width = double.IsNaN(_chatWindow.Width) || _chatWindow.Width <= 0
            ? _chatWindow.MinWidth
            : _chatWindow.Width;
        var height = double.IsNaN(_chatWindow.Height) || _chatWindow.Height <= 0
            ? _chatWindow.MinHeight
            : _chatWindow.Height;

        var left = workArea.Left + (workArea.Width - width) / 2;
        var top = workArea.Top + (workArea.Height - height) / 2;

        _chatWindow.Left = Math.Clamp(left, workArea.Left + 12, workArea.Right - width - 12);
        _chatWindow.Top = Math.Clamp(top, workArea.Top + 12, workArea.Bottom - height - 12);
        App.Log($"ChatWindow positioned at {_chatWindow.Left},{_chatWindow.Top} size {width}x{height}.");
    }

    private Point GetScreenPointInDips(Point pointInWindow)
    {
        var screenPoint = PointToScreen(pointInWindow);
        var source = PresentationSource.FromVisual(this);
        return source?.CompositionTarget?.TransformFromDevice.Transform(screenPoint) ?? screenPoint;
    }

    private static void BringChatWindowToFront(ChatWindow chatWindow)
    {
        var handle = new WindowInteropHelper(chatWindow).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        BringWindowToTop(handle);
        SetForegroundWindow(handle);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
