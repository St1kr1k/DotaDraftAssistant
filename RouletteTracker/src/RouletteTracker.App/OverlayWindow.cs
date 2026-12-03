using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RouletteTracker.Core;

namespace RouletteTracker.App;

/// <summary>Маленькое окошко поверх игры (игра должна быть в режиме «Окно без рамки» / «В окне»).</summary>
public sealed class OverlayWindow : Window
{
    private readonly TextBlock _last = new() { FontSize = 22, FontWeight = FontWeights.Bold };
    private readonly TextBlock _session = new() { FontSize = 12, Foreground = Brushes.Gainsboro };
    private readonly TextBlock _followers = new() { FontSize = 13, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _verdict = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _hyp = new() { FontSize = 12, Foreground = Brushes.LightSkyBlue, TextWrapping = TextWrapping.Wrap };
    private bool _movable;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 330;

        var stack = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(_last);
        _session.Margin = new Thickness(10, 8, 0, 0);
        head.Children.Add(_session);
        stack.Children.Add(head);
        stack.Children.Add(_followers);
        _verdict.Margin = new Thickness(0, 4, 0, 0);
        stack.Children.Add(_verdict);
        stack.Children.Add(_hyp);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 18, 18, 22)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 8),
            Child = stack,
        };

        SourceInitialized += (_, _) => Native.SetOverlayStyle(this, clickThrough: true);
        MouseLeftButtonDown += (_, e) => { if (_movable && e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Update(null, null, 0, false);
    }

    public void SetMovable(bool movable)
    {
        _movable = movable;
        Native.SetOverlayStyle(this, clickThrough: !movable);
        Cursor = movable ? Cursors.SizeAll : null;
    }

    public void Update(AnalysisReport? report, Spin? last, int sessionSpins, bool tracking)
    {
        if (last is null)
        {
            _last.Text = "—";
            _last.Foreground = Brushes.Gray;
        }
        else
        {
            var c = Wheel.ColorOf(last.Number);
            _last.Text = Wheel.Label(last.Number);
            _last.Foreground = c switch
            {
                PocketColor.Red => new SolidColorBrush(Color.FromRgb(240, 70, 70)),
                PocketColor.Green => new SolidColorBrush(Color.FromRgb(60, 200, 90)),
                _ => Brushes.White,
            };
        }
        _session.Text = (tracking ? "● " : "○ ") + $"сессия: {sessionSpins} · всего: {report?.TotalSpins ?? 0}";
        _session.Foreground = tracking ? Brushes.LightGreen : Brushes.Gray;

        if (report is null || last is null)
        {
            _followers.Text = "";
            _verdict.Text = "Ждём прокрутов…";
            _verdict.Foreground = Brushes.Gray;
            _hyp.Text = "";
            return;
        }

        _followers.Text = ReportText.Followers(report, last.Number);
        _verdict.Text = !report.EnoughData
            ? $"Мало данных ({report.ValidTransitions}/300 переходов) — совпадения пока случайны."
            : report.AnySignal ? "Есть возможный сигнал — см. «Статистика»." : "Закономерностей не найдено.";
        _verdict.Foreground = report.AnySignal && report.EnoughData ? Brushes.Gold : Brushes.Silver;

        var hyps = report.Hypotheses.Where(h => h.Hypothesis.From == last.Number).ToList();
        _hyp.Text = string.Join("\n", hyps.Select(h => "Гипотеза " + ReportText.Hypothesis(h)));
    }
}
