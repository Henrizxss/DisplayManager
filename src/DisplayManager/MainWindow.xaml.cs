using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DisplayManager.Themes;
using DisplayManager.ViewModels;
using DisplayManager.Views;

namespace DisplayManager;

public partial class MainWindow : Window
{
    private HwndSource? _windowSource;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        ThemeManager.ThemeChanged += OnThemeChanged;

        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ConfirmKeepChanges = ConfirmKeepChangesAsync;
            viewModel.Confirm = message => MessageBox.Show(this, message, "Display Manager",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }
    }

    private Task<bool> ConfirmKeepChangesAsync(int seconds, IReadOnlyList<string> warnings)
    {
        var dialog = new ConfirmChangesWindow(seconds, warnings);
        if (IsVisible)
            dialog.Owner = this;
        return Task.FromResult(dialog.ShowDialog() == true);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowChromeHelper.Apply(this);
        _windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _windowSource?.AddHook(WindowMessageHook);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => WindowChromeHelper.Apply(this);

    private void OnClosed(object? sender, EventArgs e)
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        _windowSource?.RemoveHook(WindowMessageHook);
        _windowSource = null;
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmDisplayChange = 0x007E;
        const int WmDeviceChange = 0x0219;
        const int WmSettingChange = 0x001A;
        const int DbtDevNodesChanged = 0x0007;

        if (message == WmDisplayChange ||
            (message == WmDeviceChange && wParam.ToInt32() == DbtDevNodesChanged))
        {
            Dispatcher.BeginInvoke(new Action(() =>
                (DataContext as MainViewModel)?.RefreshMonitors()));
        }
        else if (message == WmSettingChange && lParam != IntPtr.Zero &&
                 Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
        {
            Dispatcher.BeginInvoke(new Action(ThemeManager.OnSystemThemeChanged));
        }

        return IntPtr.Zero;
    }
}
