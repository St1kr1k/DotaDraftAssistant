using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using DraftAssistant.Application.Carnival;
using DraftAssistant.Presentation.Components;
using DraftAssistant.Presentation.Interop;

namespace DraftAssistant.Presentation.Carnival;

/// <summary>Окошко совета по «Балагану» поверх Dota. Click-through, из захвата экрана исключено.</summary>
public partial class CarnivalWindow : Window
{
    private readonly CarnivalOverlayViewModel _vm = new();

    public CarnivalWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        SourceInitialized += (_, _) =>
        {
            NativeWindow.ExcludeFromCapture(this);
            NativeWindow.SetClickThrough(this, true);
        };
    }

    public CarnivalOverlayViewModel Model => _vm;

    /// <summary>Окно перетащили мышью (прямоугольник в физических пикселях).</summary>
    public event EventHandler<NativeWindow.ScreenRect>? Moved;

    public bool IsMoveMode => _vm.IsMoveMode;

    public void SetMoveMode(bool on)
    {
        _vm.IsMoveMode = on;
        NativeWindow.SetClickThrough(this, !on);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.IsMoveMode || e.ButtonState != MouseButtonState.Pressed) return;
        DragMove();
        Moved?.Invoke(this, NativeWindow.GetRect(this));
    }
}

public sealed class CarnivalOverlayViewModel : ObservableObject
{
    private string _screen = "";
    private string _headline = "";
    private string _footer = "";
    private bool _isMoveMode;

    public string Screen { get => _screen; set => Set(ref _screen, value); }
    public string Headline { get => _headline; set => Set(ref _headline, value); }
    public string Footer { get => _footer; set => Set(ref _footer, value); }
    public bool IsMoveMode { get => _isMoveMode; set => Set(ref _isMoveMode, value); }

    public ObservableCollection<string> Reasons { get; } = [];
    public ObservableCollection<string> Buy { get; } = [];
    public ObservableCollection<string> Team { get; } = [];
    public bool HasBuy => Buy.Count > 0;
    public bool HasTeam => Team.Count > 0;

    public void ShowStatus(string screen, string text, string footer = "")
    {
        Screen = screen;
        Headline = text;
        Reasons.Clear();
        Buy.Clear();
        Team.Clear();
        Footer = footer;
        Raise(nameof(HasBuy));
        Raise(nameof(HasTeam));
    }

    public void ShowAdvice(CarnivalAdvice a, string footer)
    {
        Screen = a.Screen;
        Headline = a.Headline;
        Fill(Reasons, a.Reasons);
        Fill(Buy, a.Buy);
        Fill(Team, a.Team);
        Footer = footer;
        Raise(nameof(HasBuy));
        Raise(nameof(HasTeam));
    }

    private static void Fill(ObservableCollection<string> target, IEnumerable<string> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }
}
