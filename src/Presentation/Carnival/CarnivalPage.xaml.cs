using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DraftAssistant.Application.Carnival;

namespace DraftAssistant.Presentation.Carnival;

public partial class CarnivalPage : UserControl
{
    private readonly CarnivalController _c;
    private bool _loading;

    public CarnivalPage(CarnivalController controller, string? hotkeyWarning)
    {
        InitializeComponent();
        _c = controller;
        _loading = true;
        var s = _c.Settings.Current;
        (s.Model switch
        {
            var m when m.Contains("haiku") => ModelHaiku,
            var m when m.Contains("sonnet") => ModelSonnet,
            _ => ModelOpus,
        }).IsChecked = true;
        (s.Effort switch { "high" => EffortHigh, "medium" => EffortMedium, _ => EffortLow }).IsChecked = true;
        (s.ShowSeconds switch { <= 0 => ShowForever, <= 45 => Show45, _ => Show90 }).IsChecked = true;
        _loading = false;
        if (!string.IsNullOrEmpty(hotkeyWarning))
        {
            HotkeyWarning.Text = hotkeyWarning;
            HotkeyWarning.Visibility = Visibility.Visible;
        }

        UpdateKeyState();
        RefreshMemory();
        RefreshHistory();
        _c.Advisor.MemoryChanged += () => Dispatcher.InvokeAsync(RefreshMemory);
        _c.HistoryChanged += () => Dispatcher.InvokeAsync(RefreshHistory);
    }

    private void UpdateKeyState()
    {
        bool has = _c.Settings.Current.HasKey;
        KeyTitle.Text = has ? "Ключ сохранён" : "Ключ не задан";
        KeyDot.Fill = has ? (Brush)FindResource("Good") : (Brush)FindResource("Accent");
    }

    private void RefreshMemory() => MemoryList.ItemsSource = _c.Advisor.Memory.ToList();

    private void RefreshHistory() => HistoryList.ItemsSource = _c.History.ToList();

    private void OnSaveKey(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Password.Trim();
        if (key.Length == 0) { KeyStatus.Text = "Вставьте ключ в поле (он начинается с sk-ant-)"; return; }
        _c.Settings.Current.ApiKey = key;
        _c.Settings.Save();
        KeyBox.Clear();
        KeyStatus.Text = "Сохранено. Нажмите «Проверить», чтобы убедиться, что ключ работает.";
        UpdateKeyState();
    }

    private async void OnTestKey(object sender, RoutedEventArgs e)
    {
        if (!_c.Settings.Current.HasKey) { KeyStatus.Text = "Сначала сохраните ключ"; return; }
        KeyStatus.Text = "Проверяю…";
        try
        {
            var answer = await _c.AskAsync("Проверка связи. Ответь одним словом: «работает».", false, false);
            KeyStatus.Text = $"Ключ работает. Ответ модели: {answer}";
        }
        catch (Exception ex)
        {
            KeyStatus.Text = $"Не работает: {ex.Message}";
        }
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _c.Settings.Current;
        s.Model = ModelHaiku.IsChecked == true ? "claude-haiku-5-5"
                : ModelSonnet.IsChecked == true ? "claude-sonnet-5-5"
                : "claude-opus-5-5";
        s.Effort = EffortHigh.IsChecked == true ? "high" : EffortMedium.IsChecked == true ? "medium" : "low";
        s.ShowSeconds = ShowForever.IsChecked == true ? 0 : Show45.IsChecked == true ? 45 : 90;
        _c.Settings.Save();
    }

    private void OnNewRun(object sender, RoutedEventArgs e) => _c.Advisor.ResetRun();

    private void OnAddNote(object sender, RoutedEventArgs e)
    {
        _c.Advisor.AddNote(NoteBox.Text);
        NoteBox.Clear();
    }

    private void OnNoteKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OnAddNote(sender, e); e.Handled = true; }
    }

    private async void OnAsk(object sender, RoutedEventArgs e)
    {
        var q = QuestionBox.Text.Trim();
        if (q.Length == 0) return;
        if (!_c.Settings.Current.HasKey) { AnswerBox.Text = "Сначала задайте ключ API (слева)."; return; }
        AskButton.IsEnabled = false;
        AnswerBox.Text = WebSearch.IsChecked == true ? "Ищу и думаю… (до минуты)" : "Думаю…";
        try
        {
            AnswerBox.Text = await _c.AskAsync(q, AttachShot.IsChecked == true, WebSearch.IsChecked == true);
        }
        catch (Exception ex)
        {
            AnswerBox.Text = $"Ошибка: {ex.Message}";
        }
        finally
        {
            AskButton.IsEnabled = true;
        }
    }

    private void OnOpenGuide(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _c.Guide.EnsureUserCopy();
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Гайд", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnOpenShots(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_c.ShotsDirectory);
        Process.Start(new ProcessStartInfo(_c.ShotsDirectory) { UseShellExecute = true });
    }
}
