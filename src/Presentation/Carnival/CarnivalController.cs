using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using DraftAssistant.Application.Abstractions;
using DraftAssistant.Application.Carnival;
using DraftAssistant.Infrastructure.Capture;
using DraftAssistant.Infrastructure.Carnival;
using DraftAssistant.Presentation.Interop;

namespace DraftAssistant.Presentation.Carnival;

/// <summary>
/// «Балаган безумия»: горячая клавиша → снимок окна Dota → совет ИИ → окошко поверх игры.
/// Снимки последних советов сохраняются в %APPDATA%\DotaDraftAssistant\carnival-shots (для разбора, 20 штук).
/// </summary>
public sealed class CarnivalController
{
    private const int KeepShots = 20;

    private readonly CarnivalSettingsStore _settings;
    private readonly CarnivalAdvisor _advisor;
    private readonly IScreenCaptureService _capture;
    private readonly IAppLog _log;
    private readonly CarnivalWindow _window = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<string> _history = [];
    private DateTimeOffset? _hideAt;
    private bool _busy;

    public CarnivalController(CarnivalSettingsStore settings, CarnivalAdvisor advisor, CarnivalGuide guide,
                              IScreenCaptureService capture, string shotsDirectory, IAppLog log)
    {
        _settings = settings;
        _advisor = advisor;
        _capture = capture;
        _log = log;
        Guide = guide;
        ShotsDirectory = shotsDirectory;
        NativeWindow.Handle(_window);
        _window.Moved += (_, rect) => SavePosition(rect);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public CarnivalSettingsStore Settings => _settings;
    public CarnivalAdvisor Advisor => _advisor;
    public CarnivalGuide Guide { get; }
    public string ShotsDirectory { get; }
    public IReadOnlyList<string> History => _history;

    public event Action? HistoryChanged;

    public bool IsVisible => _window.IsVisible;

    /// <summary>Ctrl+Shift+B: совет по тому, что сейчас на экране.</summary>
    public async void AdviseFromScreen()
    {
        if (_busy) return;
        var vm = _window.Model;
        if (!_settings.Current.HasKey)
        {
            vm.ShowStatus("нет ключа", "Задайте ключ Anthropic API в разделе «Балаган» главного окна");
            Show(TimeSpan.FromSeconds(8));
            return;
        }

        string shotPath = Path.Combine(ShotsDirectory, $"{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
        byte[]? jpeg;
        try { jpeg = CarnivalScreenshot.Capture(_capture, shotPath); }
        catch (Exception ex) { _log.Error("Балаган: снимок экрана", ex); jpeg = null; }
        if (jpeg is null)
        {
            vm.ShowStatus("нет игры", "Не вижу окно Dota 2 (игра свёрнута или не запущена)");
            Show(TimeSpan.FromSeconds(6));
            return;
        }
        CleanupShots();

        _busy = true;
        vm.ShowStatus("думаю…", "Смотрю экран…", ModelLine());
        Show(null);
        var sw = Stopwatch.StartNew();
        try
        {
            var advice = await Task.Run(() => _advisor.AdviseAsync(jpeg, CancellationToken.None));
            vm.ShowAdvice(advice, $"{ModelLine()} · {sw.Elapsed.TotalSeconds:0} с · Ctrl+Shift+O — скрыть");
            AddHistory($"{DateTime.Now:HH:mm} · {advice.Screen}: {advice.Headline}" +
                       (advice.Reasons.Count > 0 ? "\n" + string.Join("\n", advice.Reasons) : ""));
            int seconds = _settings.Current.ShowSeconds;
            Show(seconds > 0 ? TimeSpan.FromSeconds(seconds) : null);
        }
        catch (Exception ex)
        {
            _log.Warn($"Балаган: совет не получен: {ex.Message}");
            vm.ShowStatus("ошибка", ex.Message, "Подробности — в логе программы");
            Show(TimeSpan.FromSeconds(12));
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Вопрос из главного окна.</summary>
    public async Task<string> AskAsync(string question, bool attachScreenshot, bool webSearch)
    {
        byte[]? jpeg = null;
        if (attachScreenshot)
        {
            jpeg = CarnivalScreenshot.Capture(_capture, Path.Combine(ShotsDirectory, $"{DateTime.Now:yyyyMMdd_HHmmss}_q.jpg"));
            if (jpeg is null) return "Не вижу окно Dota 2, поэтому снимок не приложен. Снимите галочку или откройте игру.";
            CleanupShots();
        }
        return await Task.Run(() => _advisor.AskAsync(question, jpeg, webSearch, CancellationToken.None));
    }

    public void NewRun()
    {
        _advisor.ResetRun();
        _window.Model.ShowStatus("новый забег", "Память забега очищена");
        Show(TimeSpan.FromSeconds(3));
    }

    /// <summary>Скрыть совет. Возвращает false, если он и так не был виден.</summary>
    public bool Hide()
    {
        if (!_window.IsVisible || _window.IsMoveMode) return false;
        _window.Hide();
        _hideAt = null;
        return true;
    }

    public void SetMoveMode(bool on)
    {
        if (on && !_window.IsVisible)
        {
            if (string.IsNullOrEmpty(_window.Model.Headline))
                _window.Model.ShowStatus("пример", "Здесь будет совет по «Балагану»");
            _window.Show();
        }
        _window.SetMoveMode(on);
        if (on) { _hideAt = null; Position(); }
        else Show(TimeSpan.FromSeconds(3));
    }

    private void Show(TimeSpan? linger)
    {
        _hideAt = linger is { } l ? DateTimeOffset.Now + l : null;
        if (!_window.IsVisible) _window.Show();
        Position();
    }

    private void Tick()
    {
        if (!_window.IsVisible || _window.IsMoveMode) return;
        if (_hideAt is { } at && DateTimeOffset.Now >= at && !_busy) { Hide(); return; }
        Position();
    }

    /// <summary>По умолчанию — справа, на трети высоты (верх занят окошком драфта и панелью героев).</summary>
    private void Position()
    {
        if (_window.IsMoveMode) return;
        var game = _capture.FindGameWindow();
        if (game is null || game.IsMinimized) return;
        var c = game.ClientRect;
        var size = NativeWindow.GetRect(_window);
        var s = _settings.Current;
        int x, y;
        if (s.PositionX < 0 || s.PositionY < 0)
        {
            x = c.Right - size.Width - (int)(c.Width * 0.012);
            y = c.Y + (int)(c.Height * 0.30);
        }
        else
        {
            x = c.X + (int)(c.Width * s.PositionX);
            y = c.Y + (int)(c.Height * s.PositionY);
        }
        x = Math.Clamp(x, c.X, Math.Max(c.X, c.Right - size.Width));
        y = Math.Clamp(y, c.Y, Math.Max(c.Y, c.Bottom - size.Height));
        NativeWindow.MoveTo(_window, x, y);
    }

    private void SavePosition(NativeWindow.ScreenRect rect)
    {
        var game = _capture.FindGameWindow();
        if (game is null || game.ClientRect.IsEmpty) return;
        var c = game.ClientRect;
        _settings.Current.PositionX = Math.Clamp((rect.Left - c.X) / (double)c.Width, 0, 1);
        _settings.Current.PositionY = Math.Clamp((rect.Top - c.Y) / (double)c.Height, 0, 1);
        _settings.Save();
    }

    private string ModelLine()
    {
        var m = _settings.Current.Model;
        string name = m.Contains("haiku") ? "Haiku" : m.Contains("sonnet") ? "Sonnet" : "Opus";
        return $"Claude {name}";
    }

    private void AddHistory(string line)
    {
        _history.Insert(0, line);
        if (_history.Count > 15) _history.RemoveAt(_history.Count - 1);
        HistoryChanged?.Invoke();
    }

    private void CleanupShots()
    {
        try
        {
            if (!Directory.Exists(ShotsDirectory)) return;
            foreach (var old in new DirectoryInfo(ShotsDirectory).GetFiles("*.jpg")
                         .OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepShots))
                old.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
