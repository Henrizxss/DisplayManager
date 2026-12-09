using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DisplayManager.Views;

/// <summary>
/// Pergunta se a nova configuração deve ser mantida. Fechar, pressionar Esc ou
/// deixar o tempo acabar equivale a reverter — o mesmo comportamento do Windows.
/// </summary>
public partial class ConfirmChangesWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _remaining;

    public ConfirmChangesWindow(int seconds, IReadOnlyList<string> warnings)
    {
        InitializeComponent();
        _remaining = seconds;
        SecondsRun.Text = seconds.ToString();

        if (warnings.Count > 0)
        {
            WarningsList.ItemsSource = warnings;
            WarningsList.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) =>
        {
            CenterOnPrimaryScreen();
            Animate();
            KeepButton.Focus();
            Activate();
            _timer.Start();
        };
        _timer.Tick += OnTick;
        Closed += (_, _) => _timer.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _remaining--;
        SecondsRun.Text = Math.Max(0, _remaining).ToString();
        if (_remaining <= 0)
            Finish(false);
    }

    private void OnKeep(object sender, RoutedEventArgs e) => Finish(true);

    private void OnRevert(object sender, RoutedEventArgs e) => Finish(false);

    private void Finish(bool keep)
    {
        _timer.Stop();
        if (IsLoaded && DialogResult is null)
            DialogResult = keep;
    }

    private void CenterOnPrimaryScreen()
    {
        // A tela principal pode ter mudado: centraliza na área de trabalho principal atual.
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Top + (area.Height - ActualHeight) / 2;
    }

    private void Animate()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var pop = new DoubleAnimation(0.92, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease };
        Card.RenderTransform.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, pop);
        Card.RenderTransform.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, pop);
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));

        ProgressScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, 0, TimeSpan.FromSeconds(_remaining)));
    }
}
