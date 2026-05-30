using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopAiAssistant.Models;
using DesktopAiAssistant.Services;

namespace DesktopAiAssistant;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly StartupService _startupService = new();
    private ChatWindow? _chatWindow;
    private Point _mouseDownScreenPoint;
    private DateTimeOffset _lastOpenRequest = DateTimeOffset.MinValue;
    private bool _mouseIsDown;
    private bool _dragged;
    private AppSettings _settings = new();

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
        _mouseDownScreenPoint = PointToScreen(e.GetPosition(this));
        Mouse.Capture(this);
        e.Handled = true;
    }

    private void FloatingBall_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_mouseIsDown || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPoint = PointToScreen(e.GetPosition(this));
        var movedFarEnough = Math.Abs(currentPoint.X - _mouseDownScreenPoint.X) > 4 ||
                             Math.Abs(currentPoint.Y - _mouseDownScreenPoint.Y) > 4;
        if (!movedFarEnough)
        {
            return;
        }

        _dragged = true;
        try
        {
            DragMove();
            KeepInsideWorkArea();
            _ = _settingsService.SaveFloatingBallPositionAsync(Left, Top);
        }
        catch (InvalidOperationException)
        {
            // The mouse button may have been released before DragMove starts.
        }

        e.Handled = true;
    }

    private void FloatingBall_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        App.Log("Floating ball left up.");
        _mouseIsDown = false;
        Mouse.Capture(null);
        var upPoint = PointToScreen(e.GetPosition(this));
        var movedFarEnough = Math.Abs(upPoint.X - _mouseDownScreenPoint.X) > 4 ||
                             Math.Abs(upPoint.Y - _mouseDownScreenPoint.Y) > 4;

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
    }

    private ChatWindow GetOrCreateChatWindow()
    {
        if (_chatWindow is not null)
        {
            return _chatWindow;
        }

        _chatWindow = new ChatWindow();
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

        var left = Left + Width + 12;
        var top = Math.Max(12, Top - 24);

        if (left + _chatWindow.Width > SystemParameters.WorkArea.Right)
        {
            left = Math.Max(12, Left - _chatWindow.Width - 12);
        }

        if (top + _chatWindow.Height > SystemParameters.WorkArea.Bottom)
        {
            top = SystemParameters.WorkArea.Bottom - _chatWindow.Height - 12;
        }

        _chatWindow.Left = left;
        _chatWindow.Top = top;
    }
}
