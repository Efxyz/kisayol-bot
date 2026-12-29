namespace KisayolBot.Services;

/// <summary>
/// Uygulamanın yalnızca tek bir örneğinin çalışmasını sağlar; ikinci kez açıldığında
/// çalışan örneğe kontrol panelini öne getirmesi için sinyal gönderir.
/// </summary>
public sealed class SingleInstanceManager : IDisposable
{
    private const string MutexName = @"Local\KisayolBot_SingleInstance_Mutex";
    private const string ShowPanelEventName = @"Local\KisayolBot_ShowPanel_Event";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showPanelEvent;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _listenerThread;

    public bool IsPrimaryInstance { get; }

    public SingleInstanceManager()
    {
        _mutex = new Mutex(true, MutexName, out var createdNew);
        IsPrimaryInstance = createdNew;
        _showPanelEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowPanelEventName);
    }

    public void SignalPrimaryInstance()
    {
        try
        {
            _showPanelEvent.Set();
        }
        catch
        {
            // Sinyal başarısız olsa da ikinci örnek sessizce kapanır.
        }
    }

    public void StartListening(Action onShowPanelRequested)
    {
        if (!IsPrimaryInstance || _listenerThread is not null)
        {
            return;
        }

        _listenerThread = new Thread(() =>
        {
            var handles = new WaitHandle[] { _showPanelEvent, _cts.Token.WaitHandle };
            while (!_cts.IsCancellationRequested)
            {
                var signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                {
                    onShowPanelRequested();
                }
                else
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "KisayolBot-SingleInstanceListener"
        };

        _listenerThread.Start();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _showPanelEvent.Dispose();

        if (IsPrimaryInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // Farklı thread'den çağrılırsa yoksay
            }
        }

        _mutex.Dispose();
        _cts.Dispose();
    }
}
