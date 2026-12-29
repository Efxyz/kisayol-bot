using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using KisayolBot.Models;
using KisayolBot.Services;

namespace KisayolBot;

public partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly ConfigStore _configStore;
    private readonly IStartupManager _startupManager;
    private readonly TriggerMatcher _matcher;
    private readonly MacroExecutor _macroExecutor;
    private readonly GlobalInputHookService _hookService;
    private readonly TrayIconService _trayService;
    private readonly Action _shutdownAction;

    private readonly ObservableCollection<ShortcutRowViewModel> _rows = new();

    private TriggerBinding? _pendingTrigger;
    private string? _editingShortcutId;
    private bool _allowRealClose;

    public MainWindow(
        AppConfig config,
        ConfigStore configStore,
        IStartupManager startupManager,
        TriggerMatcher matcher,
        MacroExecutor macroExecutor,
        GlobalInputHookService hookService,
        TrayIconService trayService,
        Action shutdownAction,
        string? initialStatusMessage = null)
    {
        InitializeComponent();

        _config = config;
        _configStore = configStore;
        _startupManager = startupManager;
        _matcher = matcher;
        _macroExecutor = macroExecutor;
        _hookService = hookService;
        _trayService = trayService;
        _shutdownAction = shutdownAction;

        ShortcutsItemsControl.ItemsSource = _rows;

        StartWithWindowsCheckBox.IsChecked = _config.StartWithWindows;
        PreserveClipboardCheckBox.IsChecked = _config.PreserveClipboard;

        WireEvents();
        RefreshShortcutList();
        UpdateStatusDisplay();

        if (!string.IsNullOrWhiteSpace(initialStatusMessage))
        {
            SetBottomStatus(initialStatusMessage, isError: true);
        }
        else if (!_hookService.IsInstalled)
        {
            SetBottomStatus("Uyarı: Sistem tuş dinleyicisi kurulamadı.", isError: true);
        }
    }

    public void AllowRealClose() => _allowRealClose = true;

    public void TogglePauseFromTray()
    {
        _config.Paused = !_config.Paused;
        if (_config.Paused)
        {
            _macroExecutor.CancelCurrentTyping();
        }
        ApplyAndSaveConfig();
        SetBottomStatus(_config.Paused ? "Bot duraklatıldı." : "Bot yeniden aktif edildi.");
    }

    public void ToggleStartupFromTray()
    {
        SetStartupEnabled(!_config.StartWithWindows);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_hookService.IsCapturing)
        {
            _hookService.CancelCapture();
            ResetCaptureUi();
        }

        if (_allowRealClose)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        Hide();
        _trayService.ShowMinimizedBalloonOnce();
    }

    private void WireEvents()
    {
        _hookService.CapturePreviewChanged += OnCapturePreviewChanged;
        _hookService.CaptureCompleted += OnCaptureCompleted;
        _hookService.CaptureCancelled += OnCaptureCancelled;
        _hookService.CaptureRejected += OnCaptureRejected;

        _macroExecutor.MacroStarted += item => Dispatcher.BeginInvoke(() =>
        {
            if (item.RandomMode)
            {
                SetBottomStatus($"İnsan hızında yazılıyor: {item.Trigger.ToDisplayString()} • İptal için ESC");
            }
        });

        _macroExecutor.MacroExecuted += item => Dispatcher.BeginInvoke(() =>
        {
            var mode = item.RandomMode
                ? (item.PressEnter ? "rastgele yazım + Enter" : "rastgele yazım")
                : (item.PressEnter ? "yapıştır + Enter" : "sadece yapıştır");
            SetBottomStatus($"Son tetikleme: {item.Trigger.ToDisplayString()} ({mode}) • {DateTime.Now:HH:mm:ss}");
        });

        _macroExecutor.MacroFailed += message => Dispatcher.BeginInvoke(() =>
        {
            SetBottomStatus(message, isError: true);
        });
    }

    private void OnCapturePreviewChanged(string preview)
    {
        if (!_hookService.IsCapturing)
        {
            return;
        }

        CapturedTriggerText.Text = string.IsNullOrEmpty(preview)
            ? "Dinleniyor... Bir tuşa basın (ESC: İptal)"
            : $"{preview} + ...";
    }

    private void OnCaptureCompleted(TriggerBinding binding)
    {
        _pendingTrigger = binding;
        ResetCaptureUi();
        UpdateCapturedTriggerDisplay();
        HideFormError();
    }

    private void OnCaptureCancelled()
    {
        ResetCaptureUi();
        UpdateCapturedTriggerDisplay();
        SetBottomStatus("Tuş yakalama iptal edildi.");
    }

    private void OnCaptureRejected(string reason)
    {
        TriggerHintText.Text = reason;
        TriggerHintText.Foreground = CreateBrush("#FCA5A5");
    }

    private void CaptureTriggerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hookService.IsCapturing)
        {
            _hookService.CancelCapture();
            ResetCaptureUi();
            UpdateCapturedTriggerDisplay();
            return;
        }

        HideFormError();
        _hookService.BeginCapture();

        CaptureTriggerButton.Content = "İptal Et";
        TriggerBoxBorder.BorderBrush = CreateBrush("#4F8CFF");
        CapturedTriggerText.Text = "Dinleniyor... Bir tuşa basın (ESC: İptal)";
        CapturedTriggerText.Foreground = CreateBrush("#93C5FD");
        TriggerHintText.Text = "Klavye tuşu, kombinasyon ya da mouse orta/yan tuşuna basın. Vazgeçmek için ESC veya İptal Et'e basın.";
        TriggerHintText.Foreground = CreateBrush("#93C5FD");
    }

    private void SaveShortcutButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hookService.IsCapturing)
        {
            _hookService.CancelCapture();
            ResetCaptureUi();
        }

        if (_pendingTrigger is null || !_pendingTrigger.IsValid())
        {
            ShowFormError("Lütfen geçerli bir klavye veya mouse tuşu seçin.");
            return;
        }

        var text = ShortcutTextTextBox.Text;
        var randomMode = RandomModeCheckBox.IsChecked == true;
        var randomSentences = new List<string>();
        var repeatCooldown = 10;
        var humanTyposEnabled = HumanTyposCheckBox.IsChecked == true;

        if (randomMode)
        {
            randomSentences = ParseSentenceLines(text);
            if (randomSentences.Count == 0)
            {
                ShowFormError("Rastgelelik modu için her satıra bir cümle olacak şekilde en az 1 cümle girin.");
                return;
            }

            if (!int.TryParse(RepeatCooldownTextBox.Text.Trim(), out repeatCooldown) || repeatCooldown < 0 || repeatCooldown > 1000)
            {
                ShowFormError("Bekleme sayısı 0 ile 1000 arasında bir tam sayı olmalıdır.");
                return;
            }

            text = randomSentences[0];
        }
        else if (string.IsNullOrEmpty(text))
        {
            ShowFormError("Lütfen yapıştırılacak linki veya metni girin.");
            return;
        }

        var duplicate = _config.Shortcuts.FirstOrDefault(s =>
            s.Id != _editingShortcutId &&
            s.Trigger.Equals(_pendingTrigger));

        if (duplicate is not null)
        {
            ShowFormError($"'{_pendingTrigger.ToDisplayString()}' tuşu zaten başka bir kısayolda kullanılıyor.");
            return;
        }

        var name = ShortcutNameTextBox.Text.Trim();
        var pressEnter = PressEnterCheckBox.IsChecked == true;
        var enabled = ShortcutEnabledCheckBox.IsChecked == true;

        if (_editingShortcutId is not null)
        {
            var existing = _config.Shortcuts.FirstOrDefault(s => s.Id == _editingShortcutId);
            if (existing is not null)
            {
                existing.Name = name;
                existing.Trigger = _pendingTrigger.Clone();
                existing.Text = text;
                existing.PressEnter = pressEnter;
                existing.Enabled = enabled;
                existing.RandomMode = randomMode;
                existing.RandomSentences = randomSentences;
                existing.RepeatCooldown = repeatCooldown;
                existing.HumanTyposEnabled = humanTyposEnabled;
            }

            SetBottomStatus($"Kısayol güncellendi: {_pendingTrigger.ToDisplayString()}");
        }
        else
        {
            _config.Shortcuts.Add(new ShortcutItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                Trigger = _pendingTrigger.Clone(),
                Text = text,
                PressEnter = pressEnter,
                Enabled = enabled,
                RandomMode = randomMode,
                RandomSentences = randomSentences,
                RepeatCooldown = repeatCooldown,
                HumanTyposEnabled = humanTyposEnabled
            });

            SetBottomStatus($"Yeni kısayol eklendi: {_pendingTrigger.ToDisplayString()}");
        }

        ApplyAndSaveConfig();
        RefreshShortcutList();
        ClearForm();
    }

    private void ClearFormButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hookService.IsCapturing)
        {
            _hookService.CancelCapture();
            ResetCaptureUi();
        }

        ClearForm();
    }

    private void EditShortcutButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string id })
        {
            return;
        }

        var item = _config.Shortcuts.FirstOrDefault(s => s.Id == id);
        if (item is null)
        {
            return;
        }

        if (_hookService.IsCapturing)
        {
            _hookService.CancelCapture();
            ResetCaptureUi();
        }

        _editingShortcutId = item.Id;
        _pendingTrigger = item.Trigger.Clone();

        FormHeaderText.Text = "Kısayolu Düzenle";
        SaveShortcutButton.Content = "Değişiklikleri Kaydet";
        ClearFormButton.Content = "İptal";

        ShortcutNameTextBox.Text = item.Name;
        RandomModeCheckBox.IsChecked = item.RandomMode;
        RepeatCooldownTextBox.Text = item.RepeatCooldown.ToString();
        HumanTyposCheckBox.IsChecked = item.HumanTyposEnabled;
        ShortcutTextTextBox.Text = item.RandomMode && item.RandomSentences.Count > 0
            ? string.Join(Environment.NewLine, item.RandomSentences)
            : item.Text;
        PressEnterCheckBox.IsChecked = item.PressEnter;
        ShortcutEnabledCheckBox.IsChecked = item.Enabled;

        UpdateRandomModeUi();
        HideFormError();
        UpdateCapturedTriggerDisplay();
    }

    private void DeleteShortcutButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string id })
        {
            return;
        }

        var item = _config.Shortcuts.FirstOrDefault(s => s.Id == id);
        if (item is null)
        {
            return;
        }

        _config.Shortcuts.Remove(item);
        _macroExecutor.ClearRandomHistory(item.Id);
        if (_editingShortcutId == id)
        {
            ClearForm();
        }

        ApplyAndSaveConfig();
        RefreshShortcutList();
        SetBottomStatus($"Kısayol silindi: {item.Trigger.ToDisplayString()}");
    }

    private void ShortcutEnabledCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.CheckBox { Tag: string id } cb)
        {
            return;
        }

        var item = _config.Shortcuts.FirstOrDefault(s => s.Id == id);
        if (item is null)
        {
            return;
        }

        item.Enabled = cb.IsChecked == true;
        ApplyAndSaveConfig();
        SetBottomStatus(item.Enabled
            ? $"Aktifleştirildi: {item.Trigger.ToDisplayString()}"
            : $"Pasifleştirildi: {item.Trigger.ToDisplayString()}");
    }

    private void StartWithWindowsCheckBox_Click(object sender, RoutedEventArgs e)
    {
        SetStartupEnabled(StartWithWindowsCheckBox.IsChecked == true);
    }

    private void PreserveClipboardCheckBox_Click(object sender, RoutedEventArgs e)
    {
        _config.PreserveClipboard = PreserveClipboardCheckBox.IsChecked == true;
        ApplyAndSaveConfig();
        SetBottomStatus(_config.PreserveClipboard
            ? "Önceki pano içeriği yapıştırma sonrası korunacak."
            : "Önceki pano koruması kapatıldı.");
    }

    private void PauseToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _config.Paused = !_config.Paused;
        if (_config.Paused)
        {
            _macroExecutor.CancelCurrentTyping();
        }
        ApplyAndSaveConfig();
        SetBottomStatus(_config.Paused ? "Bot duraklatıldı." : "Bot yeniden aktif edildi.");
    }

    private void RandomModeCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateRandomModeUi();
    }

    private void ShortcutTextTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (RandomModeCheckBox?.IsChecked == true)
        {
            UpdateRandomSentenceCountText();
        }
    }

    private void RepeatCooldownTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (RandomModeCheckBox?.IsChecked == true)
        {
            UpdateRandomSentenceCountText();
        }
    }

    private void MinimizeToTrayButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _trayService.ShowMinimizedBalloonOnce();
    }

    private void ExitAppButton_Click(object sender, RoutedEventArgs e)
    {
        _shutdownAction();
    }

    private void SetStartupEnabled(bool enabled)
    {
        try
        {
            _startupManager.SetEnabled(enabled);
            _config.StartWithWindows = enabled;
            StartWithWindowsCheckBox.IsChecked = enabled;
            ApplyAndSaveConfig();
            SetBottomStatus(enabled
                ? "Bilgisayar açıldığında otomatik başlatma etkinleştirildi."
                : "Bilgisayar açıldığında otomatik başlatma kapatıldı.");
        }
        catch (Exception ex)
        {
            StartWithWindowsCheckBox.IsChecked = _config.StartWithWindows;
            SetBottomStatus($"Başlangıç ayarı değiştirilemedi: {ex.Message}", isError: true);
        }
    }

    private void ApplyAndSaveConfig()
    {
        _matcher.IsPaused = _config.Paused;
        _matcher.UpdateShortcuts(_config.Shortcuts);
        _macroExecutor.UpdateSettings(_config);
        _trayService.UpdateState(_config.Paused, _config.StartWithWindows);
        UpdateStatusDisplay();

        try
        {
            _configStore.Save(_config);
        }
        catch (Exception ex)
        {
            SetBottomStatus($"Ayarlar kaydedilemedi: {ex.Message}", isError: true);
        }
    }

    private void UpdateStatusDisplay()
    {
        if (_config.Paused)
        {
            StatusBadgeBorder.Background = CreateBrush("#3B2A14");
            StatusBadgeBorder.BorderBrush = CreateBrush("#F59E0B");
            StatusBadgeText.Text = "● Duraklatıldı";
            StatusBadgeText.Foreground = CreateBrush("#FBBF24");
            PauseToggleButton.Content = "Devam Et";
        }
        else
        {
            StatusBadgeBorder.Background = CreateBrush("#163526");
            StatusBadgeBorder.BorderBrush = CreateBrush("#22C55E");
            StatusBadgeText.Text = "● Aktif";
            StatusBadgeText.Foreground = CreateBrush("#4ADE80");
            PauseToggleButton.Content = "Duraklat";
        }

        StartWithWindowsCheckBox.IsChecked = _config.StartWithWindows;
        PreserveClipboardCheckBox.IsChecked = _config.PreserveClipboard;
    }

    private void RefreshShortcutList()
    {
        _rows.Clear();
        foreach (var item in _config.Shortcuts)
        {
            _rows.Add(new ShortcutRowViewModel(item));
        }

        ShortcutCountText.Text = $"{_rows.Count} adet";
        EmptyStateBorder.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearForm()
    {
        _editingShortcutId = null;
        _pendingTrigger = null;

        FormHeaderText.Text = "Yeni Kısayol Ekle";
        SaveShortcutButton.Content = "Kısayol Ekle";
        ClearFormButton.Content = "Temizle";

        ShortcutNameTextBox.Text = string.Empty;
        RandomModeCheckBox.IsChecked = false;
        RepeatCooldownTextBox.Text = "10";
        HumanTyposCheckBox.IsChecked = true;
        ShortcutTextTextBox.Text = string.Empty;
        PressEnterCheckBox.IsChecked = true;
        ShortcutEnabledCheckBox.IsChecked = true;

        UpdateRandomModeUi();
        HideFormError();
        UpdateCapturedTriggerDisplay();
    }

    private void UpdateRandomModeUi()
    {
        var isRandom = RandomModeCheckBox.IsChecked == true;
        RandomModeOptionsPanel.Visibility = isRandom ? Visibility.Visible : Visibility.Collapsed;
        TextFieldLabel.Text = isRandom
            ? "Cümle Listesi (Her satıra 1 cümle yazın)"
            : "Yapıştırılacak Link veya Metin";

        if (isRandom)
        {
            UpdateRandomSentenceCountText();
        }
    }

    private void UpdateRandomSentenceCountText()
    {
        if (RandomSentenceCountText is null || ShortcutTextTextBox is null || RepeatCooldownTextBox is null)
        {
            return;
        }

        var count = ParseSentenceLines(ShortcutTextTextBox.Text).Count;
        var hasCooldown = int.TryParse(RepeatCooldownTextBox.Text.Trim(), out var cooldown) && cooldown >= 0;
        var recommended = hasCooldown ? cooldown + 2 : 12;

        if (count == 0)
        {
            RandomSentenceCountText.Text = $"0 cümle • Tam rastgelelik için en az {recommended} cümle önerilir";
            RandomSentenceCountText.Foreground = CreateBrush("#A5B4FC");
        }
        else if (hasCooldown && count <= cooldown)
        {
            RandomSentenceCountText.Text = $"{count} cümle girildi • Bekleme {cooldown} olduğundan otomatik olarak {Math.Max(0, count - 1)} uygulanır (en az {recommended} cümle önerilir)";
            RandomSentenceCountText.Foreground = CreateBrush("#FBBF24");
        }
        else
        {
            RandomSentenceCountText.Text = $"{count} cümle hazır • Seçilen cümle {(hasCooldown ? cooldown : 10)} yazı sonra tekrar şans kazanır";
            RandomSentenceCountText.Foreground = CreateBrush("#4ADE80");
        }
    }

    private static List<string> ParseSentenceLines(string rawText) =>
        rawText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();

    private void ResetCaptureUi()
    {
        CaptureTriggerButton.Content = "Tuş Yakala";
        TriggerBoxBorder.BorderBrush = CreateBrush("#2E3648");
    }

    private void UpdateCapturedTriggerDisplay()
    {
        if (_pendingTrigger is null)
        {
            CapturedTriggerText.Text = "Henüz tuş seçilmedi";
            CapturedTriggerText.Foreground = CreateBrush("#94A3B8");
            TriggerHintText.Text = "Klavye tuşu, kombinasyon (ör. Ctrl+F8) veya Mouse orta/yan tuş (Mouse 4-5) seçebilirsiniz.";
            TriggerHintText.Foreground = CreateBrush("#94A3B8");
            return;
        }

        var icon = _pendingTrigger.Kind == TriggerKind.Mouse ? "🖱" : "⌨";
        CapturedTriggerText.Text = $"{icon} {_pendingTrigger.ToDisplayString()}";
        CapturedTriggerText.Foreground = CreateBrush("#F1F5F9");

        if (_pendingTrigger.IsBareTypingKey())
        {
            TriggerHintText.Text = "Uyarı: Bu tuş tek başına seçildiğinde normal yazı yazarken de tetiklenir. İsterseniz Ctrl/Alt/Shift ile kombinasyon ya da F-tuşu kullanın.";
            TriggerHintText.Foreground = CreateBrush("#FBBF24");
        }
        else
        {
            TriggerHintText.Text = "Seçilen tuş kullanıma hazır.";
            TriggerHintText.Foreground = CreateBrush("#4ADE80");
        }
    }

    private void ShowFormError(string message)
    {
        FormErrorText.Text = message;
        FormErrorText.Visibility = Visibility.Visible;
    }

    private void HideFormError()
    {
        FormErrorText.Text = string.Empty;
        FormErrorText.Visibility = Visibility.Collapsed;
    }

    private void SetBottomStatus(string message, bool isError = false)
    {
        BottomStatusText.Text = message;
        BottomStatusText.Foreground = isError ? CreateBrush("#FCA5A5") : CreateBrush("#94A3B8");
    }

    private static SolidColorBrush CreateBrush(string hex)
    {
        var brush = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

public sealed class ShortcutRowViewModel
{
    public ShortcutRowViewModel(ShortcutItem item)
    {
        Id = item.Id;
        Enabled = item.Enabled;

        var icon = item.Trigger.Kind == TriggerKind.Mouse ? "🖱" : "⌨";
        TriggerDisplay = $"{icon} {item.Trigger.ToDisplayString()}";
        DisplayTitle = string.IsNullOrWhiteSpace(item.Name) ? "İsimsiz Kısayol" : item.Name;

        FullText = item.RandomMode && item.RandomSentences.Count > 0
            ? string.Join(Environment.NewLine, item.RandomSentences)
            : item.Text;

        var previewSource = item.RandomMode && item.RandomSentences.Count > 0
            ? item.RandomSentences[0]
            : item.Text;
        var singleLine = previewSource.Replace("\r\n", " ↵ ").Replace('\n', ' ');
        TextPreview = singleLine.Length > 90 ? singleLine[..87] + "..." : singleLine;

        if (item.RandomMode)
        {
            var sentenceCount = RandomSentenceSelector.GetCleanSentences(item).Count;
            RandomBadgeVisibility = Visibility.Visible;
            RandomBadgeText = $"🎲 Rastgele • {sentenceCount} cümle";
        }
        else
        {
            RandomBadgeVisibility = Visibility.Collapsed;
            RandomBadgeText = string.Empty;
        }

        if (item.PressEnter)
        {
            EnterBadgeText = "↵ Enter Bas";
            EnterBadgeBackground = CreateFrozenBrush("#163526");
            EnterBadgeBorder = CreateFrozenBrush("#22C55E");
            EnterBadgeForeground = CreateFrozenBrush("#4ADE80");
        }
        else
        {
            EnterBadgeText = "Sadece Yapıştır";
            EnterBadgeBackground = CreateFrozenBrush("#242B3A");
            EnterBadgeBorder = CreateFrozenBrush("#3B465E");
            EnterBadgeForeground = CreateFrozenBrush("#CBD5E1");
        }
    }

    public string Id { get; }
    public bool Enabled { get; set; }
    public string TriggerDisplay { get; }
    public string DisplayTitle { get; }
    public string TextPreview { get; }
    public string FullText { get; }
    public Visibility RandomBadgeVisibility { get; }
    public string RandomBadgeText { get; }
    public string EnterBadgeText { get; }
    public System.Windows.Media.Brush EnterBadgeBackground { get; }
    public System.Windows.Media.Brush EnterBadgeBorder { get; }
    public System.Windows.Media.Brush EnterBadgeForeground { get; }

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
