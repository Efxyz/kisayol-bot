using System.Threading.Channels;
using KisayolBot.Models;

namespace KisayolBot.Services;

/// <summary>
/// Tetiklenen kısayolu sırayla panoya yazar, yapıştırır, isteğe bağlı Enter'a basar
/// ve gerekirse önceki panoyu geri yükler.
/// </summary>
public sealed class MacroExecutor : IDisposable
{
    private readonly IClipboardService _clipboard;
    private readonly IInputSender _inputSender;
    private readonly BotLogger _logger;
    private readonly RandomSentenceSelector _randomSelector;
    private readonly HumanTypingPlanner _typingPlanner;
    private readonly Random _random;
    private readonly Channel<ShortcutItem> _queue;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _typingCtsSync = new();
    private readonly Task _workerTask;

    private CancellationTokenSource? _activeTypingCts;
    private volatile bool _isHumanTypingActive;
    private volatile bool _preserveClipboard = true;
    private volatile int _pasteDelayMs = 35;
    private volatile int _enterDelayMs = 50;
    private volatile int _clipboardRestoreDelayMs = 160;

    public MacroExecutor(
        IClipboardService clipboard,
        IInputSender inputSender,
        BotLogger logger,
        RandomSentenceSelector? randomSelector = null,
        HumanTypingPlanner? typingPlanner = null,
        Random? random = null)
    {
        _clipboard = clipboard;
        _inputSender = inputSender;
        _logger = logger;
        _random = random ?? Random.Shared;
        _randomSelector = randomSelector ?? new RandomSentenceSelector(_random);
        _typingPlanner = typingPlanner ?? new HumanTypingPlanner();

        _queue = Channel.CreateBounded<ShortcutItem>(new BoundedChannelOptions(2)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });

        _workerTask = Task.Run(ProcessQueueAsync);
    }

    public bool IsHumanTypingActive => _isHumanTypingActive;

    public event Action<ShortcutItem>? MacroStarted;
    public event Action<ShortcutItem>? MacroExecuted;
    public event Action<string>? MacroFailed;

    public void UpdateSettings(AppConfig config)
    {
        _preserveClipboard = config.PreserveClipboard;
        _pasteDelayMs = Math.Clamp(config.PasteDelayMs, 10, 1000);
        _enterDelayMs = Math.Clamp(config.EnterDelayMs, 10, 1000);
        _clipboardRestoreDelayMs = Math.Clamp(config.ClipboardRestoreDelayMs, 50, 2000);
    }

    public bool Enqueue(ShortcutItem item)
    {
        if (_isHumanTypingActive)
        {
            return false;
        }

        return _queue.Writer.TryWrite(item.Clone());
    }

    public void CancelCurrentTyping()
    {
        lock (_typingCtsSync)
        {
            try
            {
                _activeTypingCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Zaten tamamlandı
            }
        }
    }

    public void ClearRandomHistory(string shortcutId) => _randomSelector.ClearHistory(shortcutId);

    private async Task ProcessQueueAsync()
    {
        try
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                await ExecuteAsync(item, _cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal kapanış
        }
    }

    public async Task ExecuteAsync(ShortcutItem item, CancellationToken cancellationToken = default)
    {
        if (item.RandomMode)
        {
            await ExecuteRandomHumanTypingAsync(item, cancellationToken);
            return;
        }

        try
        {
            ClipboardSnapshot? previousSnapshot = _preserveClipboard
                ? _clipboard.TryReadText()
                : null;

            if (!_clipboard.TryWriteText(item.Text, out var seqAfterWrite))
            {
                const string msg = "Pano kilitli olduğu için metin kopyalanamadı.";
                _logger.Error($"{msg} Kısayol: {item.Trigger.ToDisplayString()}");
                MacroFailed?.Invoke(msg);
                return;
            }

            await Task.Delay(_pasteDelayMs, cancellationToken);

            _inputSender.ReleaseModifiers();
            _inputSender.SendCtrlV();

            if (item.PressEnter)
            {
                await Task.Delay(_enterDelayMs, cancellationToken);
                _inputSender.ReleaseModifiers();
                _inputSender.SendEnter();
            }

            if (_preserveClipboard && previousSnapshot is not null)
            {
                await Task.Delay(_clipboardRestoreDelayMs, cancellationToken);
                if (_clipboard.GetSequenceNumber() == seqAfterWrite)
                {
                    _clipboard.TryWriteText(previousSnapshot.Text, out _);
                }
            }

            MacroExecuted?.Invoke(item);
        }
        catch (OperationCanceledException)
        {
            // İptal edildi
        }
        catch (Exception ex)
        {
            _logger.Error("Makro yürütme hatası", ex);
            MacroFailed?.Invoke($"Kısayol çalıştırılamadı: {ex.Message}");
        }
    }

    private async Task ExecuteRandomHumanTypingAsync(ShortcutItem item, CancellationToken cancellationToken)
    {
        var selectedSentence = _randomSelector.SelectNext(item);
        if (string.IsNullOrEmpty(selectedSentence))
        {
            const string msg = "Rastgelelik modu için en az bir cümle girin.";
            MacroFailed?.Invoke(msg);
            return;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_typingCtsSync)
        {
            _activeTypingCts = linkedCts;
            _isHumanTypingActive = true;
        }

        MacroStarted?.Invoke(item);

        try
        {
            var token = linkedCts.Token;
            await Task.Delay(_pasteDelayMs, token);
            _inputSender.ReleaseModifiers();

            var steps = _typingPlanner.BuildPlan(selectedSentence, item.HumanTyposEnabled, _random);
            foreach (var step in steps)
            {
                if (step.DelayBeforeMs > 0)
                {
                    await Task.Delay(step.DelayBeforeMs, token);
                }

                switch (step.Kind)
                {
                    case TypingStepKind.TypeChar:
                        _inputSender.SendUnicodeChar(step.Character);
                        break;
                    case TypingStepKind.Backspace:
                        _inputSender.SendBackspace();
                        break;
                    case TypingStepKind.Pause:
                        break;
                }
            }

            if (item.PressEnter)
            {
                await Task.Delay(_random.Next(120, 240), token);
                _inputSender.ReleaseModifiers();
                _inputSender.SendEnter();
            }

            MacroExecuted?.Invoke(item);
        }
        catch (OperationCanceledException)
        {
            MacroFailed?.Invoke("Yazım ESC veya duraklatma ile iptal edildi.");
        }
        catch (Exception ex)
        {
            _logger.Error("Rastgele insan yazımı hatası", ex);
            MacroFailed?.Invoke($"Kısayol çalıştırılamadı: {ex.Message}");
        }
        finally
        {
            lock (_typingCtsSync)
            {
                _isHumanTypingActive = false;
                if (ReferenceEquals(_activeTypingCts, linkedCts))
                {
                    _activeTypingCts = null;
                }
            }
        }
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _cts.Cancel();

        try
        {
            _workerTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // Kapanışta beklenmeyen istisnaları yut
        }

        _cts.Dispose();
    }
}
