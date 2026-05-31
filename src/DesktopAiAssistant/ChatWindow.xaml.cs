using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DesktopAiAssistant.Models;
using DesktopAiAssistant.Services;
using DesktopAiAssistant.Services.Ai;
using DesktopAiAssistant.Services.Files;
using DesktopAiAssistant.ViewModels;
using Microsoft.Win32;

namespace DesktopAiAssistant;

public partial class ChatWindow : Window
{
    private const int DefaultContextLimit = 128000;
    private const double AutoCompressThreshold = 0.92;
    private const double DefaultCompactWindowWidth = 420;
    private const double DefaultCompactWindowHeight = 540;
    private const double MaxRestoredCompactWindowWidth = 680;
    private const double MaxRestoredCompactWindowHeight = 820;
    private readonly LocalDatabase _database = new();
    private readonly SettingsService _settingsService;
    private readonly AttachmentFileExtractor _fileExtractor = new();
    private readonly WebSearchClient _webSearchClient = new();
    private readonly ObservableCollection<ChatMessageViewModel> _messages = [];
    private readonly ObservableCollection<string> _attachments = [];
    private readonly ObservableCollection<ChatSessionViewModel> _sessions = [];
    private AppSettings _settings = new();
    private ChatSession? _currentSession;
    private bool _isEnglish;
    private bool _isDarkTheme = true;
    private bool _isLoading;
    private int _contextLimit = DefaultContextLimit;
    private Point _windowDragStartScreenPoint;
    private double _windowDragStartLeft;
    private double _windowDragStartTop;
    private bool _isWindowDragging;

    public ChatWindow()
    {
        _settingsService = new SettingsService(_database);
        InitializeComponent();
        MessagesList.ItemsSource = _messages;
        AttachmentList.ItemsSource = _attachments;
        ConversationList.ItemsSource = _sessions;
        Loaded += ChatWindow_Loaded;
        Closing += ChatWindow_Closing;
    }

    private async void ChatWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        try
        {
            await _database.InitializeAsync();
            _settings = await _settingsService.GetSettingsAsync();
            Width = RestoreCompactSize(_settings.WindowWidth, MinWidth, DefaultCompactWindowWidth, MaxRestoredCompactWindowWidth);
            Height = RestoreCompactSize(_settings.WindowHeight, MinHeight, DefaultCompactWindowHeight, MaxRestoredCompactWindowHeight);
            _isEnglish = _settings.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            _isDarkTheme = !_settings.Theme.Equals("light", StringComparison.OrdinalIgnoreCase);
            ApplyLanguage();
            ApplyTheme();
            SelectProvider(_settings.SelectedProvider);
            await LoadSessionsAsync();
            await RefreshModelsAsync(showErrors: false);
            UpdateModelBadge();
            UpdatePromptPlaceholder();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private async Task LoadSessionsAsync(string? search = null)
    {
        var sessions = string.IsNullOrWhiteSpace(search)
            ? await _database.GetSessionsAsync()
            : await _database.SearchSessionsAsync(search);

        _sessions.Clear();
        foreach (var session in sessions)
        {
            _sessions.Add(new ChatSessionViewModel(session));
        }

        if (_currentSession is null && _sessions.Count > 0)
        {
            ConversationList.SelectedIndex = 0;
        }
    }

    private async Task EnsureSessionAsync(string? titleSeed = null)
    {
        if (_currentSession is not null)
        {
            return;
        }

        _currentSession = await _database.CreateSessionAsync(CreateTitle(titleSeed));
        UpdateChatTitle();
        await LoadSessionsAsync();
        SelectSessionInList(_currentSession.Id);
    }

    private async Task LoadMessagesAsync(string sessionId)
    {
        var messages = await _database.GetMessagesAsync(sessionId);
        _messages.Clear();
        foreach (var message in messages)
        {
            _messages.Add(new ChatMessageViewModel
            {
                Role = message.Role == ChatMessageRole.Assistant ? "assistant" : "user",
                Content = message.Content,
                TimeText = message.CreatedAt.LocalDateTime.ToString("HH:mm")
            });
        }

        ScrollMessagesToEnd();
        UpdateChatTitle();
        UpdateContextMeter();
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e)
    {
        await SendPromptAsync();
    }

    private async void PromptBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.Enter || e.Key == Key.Return) && Keyboard.Modifiers != ModifierKeys.Shift)
        {
            e.Handled = true;
            await SendPromptAsync();
        }
    }

    private async Task SendPromptAsync()
    {
        var prompt = PromptBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt) && _attachments.Count == 0)
        {
            return;
        }

        if (GetEstimatedContextTokens() > _contextLimit * AutoCompressThreshold)
        {
            CompressContextInView();
        }

        var model = ModelBox.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(model))
        {
            await ShowMissingModelConfigurationAsync();
            return;
        }

        model = CleanModelId(model);
        if (model is "请先设置 API Key" or "Set API key first" or "未获取到模型" or "No models returned" or "无法获取模型列表" or "Cannot load models")
        {
            await ShowMissingModelConfigurationAsync();
            return;
        }

        var options = BuildProviderOptions();
        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            await ShowMissingModelConfigurationAsync();
            return;
        }

        await EnsureSessionAsync(prompt);
        var sessionId = _currentSession!.Id;
        var attachmentPaths = _attachments.ToArray();
        PromptBox.Clear();
        _attachments.Clear();

        var userContent = prompt.Length > 0 ? prompt : (_isEnglish ? "[Attachments]" : "[附件]");
        _messages.Add(new ChatMessageViewModel { Role = "user", Content = userContent });
        UpdateContextMeter();
        var savedAttachments = attachmentPaths.Select(CreateChatAttachment).ToArray();
        await _database.AddMessageAsync(sessionId, ChatMessageRole.User, userContent, savedAttachments);

        var assistantMessage = new ChatMessageViewModel { Role = "assistant", Content = string.Empty };
        _messages.Add(assistantMessage);
        ScrollMessagesToEnd();

        SendButton.IsEnabled = false;
        try
        {
            var extractedAttachments = await ExtractAttachmentsAsync(attachmentPaths);
            var searchResponse = await MaybeSearchAsync(prompt);
            var messages = BuildAiMessages(prompt, extractedAttachments, searchResponse);
            var fullAnswer = string.Empty;

            await _settingsService.SaveSelectedModelAsync(model);
            _settings = _settings with { SelectedModel = model };

            using var client = new OpenAiCompatibleChatClient(options);
            await foreach (var delta in client.StreamChatCompletionsAsync(
                               new AiChatRequest { Model = model, Messages = messages },
                               CancellationToken.None))
            {
                if (!string.IsNullOrEmpty(delta.Content))
                {
                    fullAnswer += delta.Content;
                    assistantMessage.Content += delta.Content;
                    MessagesList.Items.Refresh();
                    ScrollMessagesToEnd();
                }
            }

            if (searchResponse is not null)
            {
                var sources = WebSearchClient.BuildSourcesText(searchResponse);
                fullAnswer += sources;
                assistantMessage.Content += sources;
            }

            if (string.IsNullOrWhiteSpace(fullAnswer))
            {
                fullAnswer = _isEnglish ? "(No content returned.)" : "（模型没有返回内容。）";
                assistantMessage.Content = fullAnswer;
            }

            await _database.AddMessageAsync(sessionId, ChatMessageRole.Assistant, fullAnswer);
            await LoadSessionsAsync(SearchBox.Text);
            SelectSessionInList(sessionId);
        }
        catch (Exception ex)
        {
            var error = (_isEnglish ? "Request failed: " : "请求失败：") + ex.Message;
            assistantMessage.Content = error;
            await _database.AddMessageAsync(sessionId, ChatMessageRole.Assistant, error);
        }
        finally
        {
            SendButton.IsEnabled = true;
            MessagesList.Items.Refresh();
            UpdateContextMeter();
            ScrollMessagesToEnd();
        }
    }

    private async Task<IReadOnlyList<AttachmentContent>> ExtractAttachmentsAsync(IReadOnlyList<string> paths)
    {
        var results = new List<AttachmentContent>();
        foreach (var path in paths)
        {
            var result = await _fileExtractor.ExtractAsync(path);
            results.Add(result.Content);
        }

        return results;
    }

    private async Task<WebSearchResponse?> MaybeSearchAsync(string prompt)
    {
        if (!_settings.WebSearchEnabled || string.IsNullOrWhiteSpace(prompt))
        {
            return null;
        }

        try
        {
            return await _webSearchClient.SearchAsync(_settings.SearchServiceUrl, prompt, 6);
        }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyList<AiChatMessage> BuildAiMessages(
        string prompt,
        IReadOnlyList<AttachmentContent> attachments,
        WebSearchResponse? searchResponse)
    {
        var messages = new List<AiChatMessage>
        {
            new()
            {
                Role = AiChatRole.System,
                Text = "You are Desktop AI Assistant in a compact floating desktop window. Answer in concise, high-density Markdown. Prefer scannable card-like structure: short headings, bullets, emoji when useful, tables for comparisons, and compact code blocks. Avoid long plain paragraphs. If web search results are provided, cite source links."
            }
        };

        if (searchResponse is not null)
        {
            messages.Add(new AiChatMessage
            {
                Role = AiChatRole.System,
                Text = WebSearchClient.BuildSearchContext(searchResponse)
            });
        }

        messages.Add(new AiChatMessage
        {
            Role = AiChatRole.User,
            Text = prompt,
            Attachments = attachments
        });

        return messages;
    }

    private ChatAttachment CreateChatAttachment(string path)
    {
        var info = new FileInfo(path);
        return new ChatAttachment
        {
            FileName = info.Name,
            LocalPath = path,
            ContentType = GetMimeType(path),
            SizeBytes = info.Exists ? info.Length : 0
        };
    }

    private static string GetMimeType(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xls" => "application/vnd.ms-excel",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".csv" => "text/csv",
            _ => "application/octet-stream"
        };
    }

    private AiProviderOptions BuildProviderOptions()
    {
        var kind = GetSelectedProvider();
        return new AiProviderOptions
        {
            Kind = kind,
            ApiKey = kind switch
            {
                AiProviderKind.DeepSeek => _settings.DeepSeekApiKey ?? string.Empty,
                AiProviderKind.Qwen => _settings.QwenApiKey ?? string.Empty,
                AiProviderKind.Custom => _settings.CustomApiKey ?? string.Empty,
                _ => _settings.OpenAiApiKey ?? string.Empty
            },
            BaseUrl = kind == AiProviderKind.Custom ? _settings.CustomBaseUrl : null
        };
    }

    private AiProviderKind GetSelectedProvider()
    {
        var selected = (ProviderBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        return selected switch
        {
            "DeepSeek" => AiProviderKind.DeepSeek,
            "Qwen" => AiProviderKind.Qwen,
            "Custom" => AiProviderKind.Custom,
            _ => AiProviderKind.OpenAI
        };
    }

    public async Task OpenSettingsFromShellAsync()
    {
        await OpenSettingsAsync();
    }

    public async Task ToggleLanguageFromShellAsync()
    {
        await ToggleLanguageAsync();
    }

    public async Task AddAttachmentsFromShellAsync()
    {
        await AddAttachmentsAsync();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || HasInteractiveAncestor(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _isWindowDragging = true;
        _windowDragStartScreenPoint = GetScreenPointInDips(e.GetPosition(this));
        _windowDragStartLeft = Left;
        _windowDragStartTop = Top;

        if (sender is UIElement element)
        {
            element.CaptureMouse();
        }

        e.Handled = true;
    }

    private void Header_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isWindowDragging || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPoint = GetScreenPointInDips(e.GetPosition(this));
        Left = _windowDragStartLeft + currentPoint.X - _windowDragStartScreenPoint.X;
        Top = _windowDragStartTop + currentPoint.Y - _windowDragStartScreenPoint.Y;
        e.Handled = true;
    }

    private void Header_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isWindowDragging = false;
        if (sender is UIElement element && element.IsMouseCaptured)
        {
            element.ReleaseMouseCapture();
        }

        e.Handled = true;
    }

    private static bool HasInteractiveAncestor(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or ComboBox or TextBox or ListBox)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private Point GetScreenPointInDips(Point pointInWindow)
    {
        var screenPoint = PointToScreen(pointInWindow);
        var source = PresentationSource.FromVisual(this);
        return source?.CompositionTarget?.TransformFromDevice.Transform(screenPoint) ?? screenPoint;
    }

    private void ResizeLeft_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromLeft(e.HorizontalChange);
    }

    private void ResizeRight_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromRight(e.HorizontalChange);
    }

    private void ResizeTop_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromTop(e.VerticalChange);
    }

    private void ResizeBottom_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromBottom(e.VerticalChange);
    }

    private void ResizeTopLeft_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromLeft(e.HorizontalChange);
        ResizeFromTop(e.VerticalChange);
    }

    private void ResizeTopRight_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromRight(e.HorizontalChange);
        ResizeFromTop(e.VerticalChange);
    }

    private void ResizeBottomLeft_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromLeft(e.HorizontalChange);
        ResizeFromBottom(e.VerticalChange);
    }

    private void ResizeBottomRight_DragDelta(object sender, DragDeltaEventArgs e)
    {
        ResizeFromRight(e.HorizontalChange);
        ResizeFromBottom(e.VerticalChange);
    }

    private void ResizeFromLeft(double horizontalChange)
    {
        var currentWidth = ActualWidth > 0 ? ActualWidth : Width;
        var newWidth = Math.Max(MinWidth, currentWidth - horizontalChange);
        Left += currentWidth - newWidth;
        Width = newWidth;
    }

    private void ResizeFromRight(double horizontalChange)
    {
        var currentWidth = ActualWidth > 0 ? ActualWidth : Width;
        Width = Math.Max(MinWidth, currentWidth + horizontalChange);
    }

    private void ResizeFromTop(double verticalChange)
    {
        var currentHeight = ActualHeight > 0 ? ActualHeight : Height;
        var newHeight = Math.Max(MinHeight, currentHeight - verticalChange);
        Top += currentHeight - newHeight;
        Height = newHeight;
    }

    private void ResizeFromBottom(double verticalChange)
    {
        var currentHeight = ActualHeight > 0 ? ActualHeight : Height;
        Height = Math.Max(MinHeight, currentHeight + verticalChange);
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private async void AttachmentButton_Click(object sender, RoutedEventArgs e)
    {
        await AddAttachmentsAsync();
    }

    private async void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        _isDarkTheme = !_isDarkTheme;
        _settings = _settings with { Theme = _isDarkTheme ? "dark" : "light" };
        await _settingsService.SaveThemeAsync(_settings.Theme);
        ApplyTheme();
    }

    private async void HistoryToggleButton_Click(object sender, RoutedEventArgs e)
    {
        HistoryPane.Visibility = HistoryPane.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;

        if (HistoryPane.Visibility == Visibility.Visible)
        {
            await LoadSessionsAsync(SearchBox.Text is "搜索" or "Search" ? null : SearchBox.Text);
        }
    }

    private async Task AddAttachmentsAsync()
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Multiselect = true,
                Filter = "Supported files|*.pdf;*.doc;*.docx;*.xls;*.xlsx;*.csv;*.png;*.jpg;*.jpeg;*.webp|All files|*.*"
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            var selectedImages = dialog.FileNames.Count(IsImage);
            var existingImages = _attachments.Count(IsImage);
            if (selectedImages + existingImages > 10)
            {
                ShowInfo(_isEnglish ? "You can attach up to 10 images at once." : "一次最多只能发送 10 张图片。");
                return;
            }

            foreach (var file in dialog.FileNames)
            {
                _attachments.Add(file);
            }
        }
        finally
        {
            Activate();
        }
    }

    private static bool IsImage(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension is ".png" or ".jpg" or ".jpeg" or ".webp";
    }

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenSettingsAsync();
    }

    private async void NewChatButton_Click(object sender, RoutedEventArgs e)
    {
        _currentSession = await _database.CreateSessionAsync();
        UpdateChatTitle();
        _messages.Clear();
        _attachments.Clear();
        await LoadSessionsAsync();
        SelectSessionInList(_currentSession.Id);
    }

    private async void RenameChatButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSession is null)
        {
            return;
        }

        try
        {
            var dialog = new PromptDialog(
                _isEnglish ? "Rename" : "重命名",
                _isEnglish ? "Conversation name" : "会话名称",
                _currentSession.Title,
                _isEnglish)
            { Owner = this };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.Value))
            {
                await _database.RenameSessionAsync(_currentSession.Id, dialog.Value);
                _currentSession = _currentSession with { Title = dialog.Value };
                UpdateChatTitle();
                await LoadSessionsAsync(SearchBox.Text);
                SelectSessionInList(_currentSession.Id);
            }
        }
        finally
        {
            Activate();
        }
    }

    private async void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            this,
            _isEnglish ? "Clear all local chat records?" : "确定清空全部本地聊天记录？",
            Title,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (result != MessageBoxResult.OK)
        {
            return;
        }

        await _database.ClearAllRecordsAsync();
        _currentSession = null;
        UpdateChatTitle();
        _messages.Clear();
        _sessions.Clear();
        _attachments.Clear();
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading || !IsLoaded)
        {
            return;
        }

        var text = SearchBox.Text;
        if (text is "搜索" or "Search")
        {
            return;
        }

        await LoadSessionsAsync(text);
    }

    private async void ConversationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConversationList.SelectedItem is not ChatSessionViewModel selected)
        {
            return;
        }

        _currentSession = selected.Session;
        UpdateChatTitle();
        await LoadMessagesAsync(selected.Id);
    }

    private async void ProviderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || !IsLoaded)
        {
            return;
        }

        _settings = _settings with { SelectedProvider = GetSelectedProvider().ToString(), SelectedModel = null };
        await _settingsService.SaveSelectedProviderAsync(_settings.SelectedProvider);
        await RefreshModelsAsync(showErrors: true);
        UpdateModelBadge();
    }

    private void ModelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateContextLimitFromModel();
        UpdateContextMeter();
        UpdateModelBadge();
    }

    private async void RefreshModelsButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshModelsAsync(showErrors: true);
    }

    private void PromptBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateContextMeter();
        UpdatePromptPlaceholder();
    }

    private void PromptBox_FocusChanged(object sender, RoutedEventArgs e)
    {
        UpdatePromptPlaceholder();
    }

    private async void CompressContextButton_Click(object sender, RoutedEventArgs e)
    {
        CompressContextInView();
        if (_currentSession is not null)
        {
            await _database.AddMessageAsync(
                _currentSession.Id,
                ChatMessageRole.System,
                _isEnglish
                    ? "[Context compressed locally. Earlier messages were summarized in the visible conversation.]"
                    : "[已在本地压缩上下文。较早消息已在当前可见会话中汇总。]");
        }
    }

    private async Task RefreshModelsAsync(bool showErrors)
    {
        ModelBox.Items.Clear();
        var options = BuildProviderOptions();
        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            ModelBox.Items.Add(_isEnglish ? "Set API key first" : "请先设置 API Key");
            ModelBox.SelectedIndex = 0;
            UpdateModelBadge();
            return;
        }

        try
        {
            using var client = new OpenAiCompatibleChatClient(options);
            var models = await client.GetModelsAsync();
            if (models.Count == 0)
            {
                ModelBox.Items.Add(_isEnglish ? "No models returned" : "未获取到模型");
                ModelBox.SelectedIndex = 0;
                UpdateModelBadge();
                return;
            }

            foreach (var model in models)
            {
                ModelBox.Items.Add(model.SupportsVision ? $"{model.Id} [vision]" : model.Id);
            }

            var preferred = _settings.SelectedModel;
            var selectedIndex = 0;
            for (var index = 0; index < ModelBox.Items.Count; index++)
            {
                var item = CleanModelId(ModelBox.Items[index]?.ToString() ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(preferred) && item == preferred)
                {
                    selectedIndex = index;
                    break;
                }
            }

            ModelBox.SelectedIndex = selectedIndex;
            UpdateContextLimitFromModel();
            UpdateContextMeter();
            UpdateModelBadge();
        }
        catch (Exception ex)
        {
            ModelBox.Items.Add(_isEnglish ? "Cannot load models" : "无法获取模型列表");
            ModelBox.SelectedIndex = 0;
            UpdateModelBadge();
            if (showErrors)
            {
                ShowInfo((_isEnglish ? "Cannot load models: " : "无法获取模型列表：") + ex.Message);
            }
        }
    }

    private void SelectProvider(string provider)
    {
        foreach (var item in ProviderBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), provider, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Content?.ToString(), provider.Replace("OpenAI", "OpenAI"), StringComparison.OrdinalIgnoreCase))
            {
                ProviderBox.SelectedItem = item;
                return;
            }
        }

        ProviderBox.SelectedIndex = 0;
    }

    private void SelectSessionInList(string sessionId)
    {
        foreach (var item in _sessions)
        {
            if (item.Id == sessionId)
            {
                ConversationList.SelectedItem = item;
                break;
            }
        }
    }

    private void ApplyLanguage()
    {
        Title = _isEnglish ? "Desktop AI Assistant" : "桌面AI助手";
        SubtitleText.Text = _isEnglish ? "Chats" : "对话";
        NewChatButton.ToolTip = _isEnglish ? "New chat" : "新会话";
        HistoryToggleButton.ToolTip = _isEnglish ? "History" : "历史";
        AttachmentButton.ToolTip = _isEnglish ? "Attach files" : "添加文件";
        ComposerAttachmentButton.ToolTip = _isEnglish ? "Attach files" : "添加文件";
        SettingsButton.ToolTip = _isEnglish ? "Settings" : "设置";
        ThemeButton.ToolTip = _isEnglish ? "Toggle light/dark theme" : "切换黑白主题";
        RenameChatButton.Content = _isEnglish ? "Rename" : "重命名";
        RefreshModelsButton.ToolTip = _isEnglish ? "Reload models" : "刷新模型";
        CompressContextButton.ToolTip = _isEnglish ? "Compress context" : "压缩上下文";
        ClearHistoryButton.Content = _isEnglish ? "Clear" : "清空记录";
        SendButton.ToolTip = _isEnglish ? "Send" : "发送";
        SearchBox.Text = _isEnglish ? "Search" : "搜索";
        PromptPlaceholder.Text = _isEnglish ? "Ask anything" : "问点什么";
        UpdateChatTitle();
        UpdateContextMeter();
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        Tag = _isDarkTheme;
        ThemeButton.Content = _isDarkTheme ? "☾" : "☀";
        ThemeButton.ToolTip = _isEnglish
            ? (_isDarkTheme ? "Dark theme" : "Light theme")
            : (_isDarkTheme ? "深色模式" : "浅色模式");

        if (_isDarkTheme)
        {
            SetBrush("WindowChromeBrush", "#111214");
            SetBrush("ShellBrush", "#151618");
            SetBrush("SidebarBrush", "#17181B");
            SetBrush("CardBrush", "#1B1C20");
            SetBrush("CardAltBrush", "#232428");
            SetBrush("UserBubbleBrush", "#24262B");
            SetBrush("AssistantBubbleBrush", "#17181B");
            SetBrush("BorderQuietBrush", "#303238");
            SetBrush("TextMainBrush", "#F4F4F5");
            SetBrush("TextMutedBrush", "#9CA3AF");
        }
        else
        {
            SetBrush("WindowChromeBrush", "#F3F5F8");
            SetBrush("ShellBrush", "#FFFFFF");
            SetBrush("SidebarBrush", "#F6F7FA");
            SetBrush("CardBrush", "#FFFFFF");
            SetBrush("CardAltBrush", "#EEF2F7");
            SetBrush("UserBubbleBrush", "#EEF2F8");
            SetBrush("AssistantBubbleBrush", "#FFFFFF");
            SetBrush("BorderQuietBrush", "#D9DEE8");
            SetBrush("TextMainBrush", "#111827");
            SetBrush("TextMutedBrush", "#667085");
        }

        UpdateModelBadge();
        MessagesList.Items.Refresh();
    }

    private void UpdateModelBadge()
    {
        if (!IsLoaded && ProviderIconText is null)
        {
            return;
        }

        var brand = ModelBrandResolver.Resolve(GetSelectedProvider(), CleanModelId(ModelBox.SelectedItem?.ToString() ?? string.Empty));
        ProviderIconText.Text = brand.Glyph;
        ProviderIconText.ToolTip = brand.Name;
        ModelBox.ToolTip = brand.Name;
        SetBrush("AccentBrush", brand.AccentColor);
    }

    private void UpdatePromptPlaceholder()
    {
        if (!IsLoaded)
        {
            return;
        }

        PromptPlaceholder.Visibility = string.IsNullOrEmpty(PromptBox.Text) && !PromptBox.IsKeyboardFocusWithin
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SetBrush(string key, string color)
    {
        Resources[key] = (Brush)new BrushConverter().ConvertFromString(color)!;
    }

    private async void ChatWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        await _settingsService.SaveWindowSizeAsync(Width, Height);
    }

    private static string CreateTitle(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return "新会话";
        }

        var title = prompt.Trim().ReplaceLineEndings(" ");
        return title.Length <= 24 ? title : title[..24];
    }

    private static string CleanModelId(string value)
    {
        return value.Replace(" [vision]", string.Empty, StringComparison.Ordinal).Trim();
    }

    private static double RestoreCompactSize(double saved, double minimum, double fallback, double maximum)
    {
        return double.IsNaN(saved) || double.IsInfinity(saved) || saved < minimum || saved > maximum
            ? fallback
            : saved;
    }

    private void UpdateContextLimitFromModel()
    {
        var model = CleanModelId(ModelBox.SelectedItem?.ToString() ?? string.Empty).ToLowerInvariant();
        _contextLimit = model switch
        {
            var value when value.Contains("gpt-4.1") => 1_000_000,
            var value when value.Contains("gpt-4o") => 128_000,
            var value when value.Contains("o3") => 200_000,
            var value when value.Contains("o4") => 200_000,
            var value when value.Contains("deepseek-v4") => 1_000_000,
            var value when value.Contains("deepseek-chat") => 1_000_000,
            var value when value.Contains("deepseek-reasoner") => 1_000_000,
            var value when value.Contains("deepseek") => 1_000_000,
            var value when value.Contains("qwen") => 128_000,
            _ => DefaultContextLimit
        };
    }

    private int GetEstimatedContextTokens()
    {
        var textLength = _messages.Sum(message => message.Content.Length) + PromptBox.Text.Length;
        var attachmentLength = _attachments.Sum(path => Path.GetFileName(path).Length + 2000);
        return Math.Max(0, (textLength + attachmentLength + 3) / 4);
    }

    private void UpdateContextMeter()
    {
        if (!IsLoaded)
        {
            return;
        }

        UpdateContextLimitFromModel();
        var used = GetEstimatedContextTokens();
        ContextText.Text = _isEnglish
            ? $"Context {FormatTokenCount(used)} / {FormatTokenCount(_contextLimit)}"
            : $"上下文 {FormatTokenCount(used)} / {FormatTokenCount(_contextLimit)}";
        CompressContextButton.IsEnabled = _messages.Count > 4;
    }

    private void UpdateChatTitle()
    {
        if (!IsLoaded)
        {
            return;
        }

        ChatTitleText.Text = _currentSession?.Title ?? (_isEnglish ? "AI Assistant" : "AI 助手");
    }

    private void CompressContextInView()
    {
        if (_messages.Count <= 4)
        {
            UpdateContextMeter();
            return;
        }

        var keep = _messages.TakeLast(4).ToArray();
        var compressedCount = _messages.Count - keep.Length;
        var summary = _isEnglish
            ? $"[Compressed context] {compressedCount} earlier messages were folded into this summary placeholder. Keep the latest conversation below as active context."
            : $"[上下文已压缩] 已将前 {compressedCount} 条较早消息折叠为摘要占位。下面保留最近对话作为活跃上下文。";

        _messages.Clear();
        _messages.Add(new ChatMessageViewModel
        {
            Role = "assistant",
            Content = summary
        });

        foreach (var message in keep)
        {
            _messages.Add(message);
        }

        MessagesList.Items.Refresh();
        UpdateContextMeter();
        ScrollMessagesToEnd();
    }

    private static string FormatTokenCount(int value)
    {
        return value >= 1000 ? $"{value / 1000.0:0.#}k" : value.ToString();
    }

    private void ShowInfo(string message)
    {
        MessageBox.Show(this, message, Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task ShowMissingModelConfigurationAsync()
    {
        var result = MessageBox.Show(
            this,
            _isEnglish
                ? "No model is configured. Open settings now?\n\nChoose No to close the app."
                : "当前没有配置可用模型。是否现在打开设置？\n\n选择“否”将关闭程序。",
            Title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (result == MessageBoxResult.Yes)
        {
            await OpenSettingsAsync();
        }
        else
        {
            Application.Current.Shutdown();
        }
    }

    private async Task OpenSettingsAsync()
    {
        var dialog = new SettingsWindow(_settings, _isEnglish) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _settings = dialog.Settings;
            await _settingsService.SaveSettingsAsync(_settings);
            await RefreshModelsAsync(showErrors: true);
        }

        Activate();
    }

    private async Task ToggleLanguageAsync()
    {
        _isEnglish = !_isEnglish;
        _settings = _settings with { Language = _isEnglish ? "en-US" : "zh-CN" };
        await _settingsService.SaveLanguageAsync(_settings.Language);
        ApplyLanguage();
    }

    private void ScrollMessagesToEnd()
    {
        MessagesScrollViewer.ScrollToEnd();
    }
}
