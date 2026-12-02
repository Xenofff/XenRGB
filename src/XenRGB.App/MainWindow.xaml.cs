using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;
using XenRGB.App.Services;

namespace XenRGB.App;

internal sealed class SimpleCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute();
}

public sealed partial class MainWindow : Window
{
    private readonly AppCoordinator _coord;
    private IntPtr _hwnd;
    private SUBCLASSPROC? _subclassDelegate;
    private bool _isExiting;

    public MainWindow()
    {
        InitializeComponent();

        _coord = new AppCoordinator();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _hwnd = WindowNative.GetWindowHandle(this);

        // Size and center window
        uint dpi = GetDpiForWindow(_hwnd);
        float scale = (dpi == 0 ? 96f : dpi) / 96f;
        int minWidth = (int)(1560 * scale);
        int minHeight = (int)(1090 * scale);

        var windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Resize(new Windows.Graphics.SizeInt32(minWidth, minHeight));

        try
        {
            string iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (System.IO.File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }
        }
        catch { }

        // Wire coordinator state changes to tray menu status
        _coord.StateChanged += (s, e) => DispatcherQueue.TryEnqueue(UpdateTrayStatus);

        // Left/double click on tray icon restores window
        var restoreCommand = new SimpleCommand(RestoreWindow);
        TrayIcon.LeftClickCommand = restoreCommand;
        TrayIcon.DoubleClickCommand = restoreCommand;

        // H.NotifyIcon PopupMenu mode invokes MenuFlyoutItem.Command rather than Click
        TrayTurnOnItem.Command = new SimpleCommand(TrayTurnOn);
        TrayTurnOffItem.Command = new SimpleCommand(TrayTurnOff);
        TrayGoodNightItem.Command = new SimpleCommand(TrayGoodNight);
        TrayOpenItem.Command = restoreCommand;
        TrayExitItem.Command = new SimpleCommand(TrayExit);

        // Subclass window procedure for Win32 power broadcasts and window sizing
        try
        {
            _subclassDelegate = new SUBCLASSPROC(WindowSubclassProc);
            SetWindowSubclass(_hwnd, _subclassDelegate, (UIntPtr)1001, IntPtr.Zero);
        }
        catch { }

        // Hook monitor power broadcast notifications
        try
        {
            _coord.MonitorProvider.HookWindowHandle(_hwnd);
        }
        catch { }

        // Handle window close -> minimize to tray if configured
        appWindow.Closing += OnAppWindowClosing;

        // Navigate to MainPage
        RootFrame.Navigate(typeof(MainPage));

        // Start coordinator in background
        _ = _coord.InitializeAsync();
    }

    private void UpdateTrayStatus()
    {
        bool isLightingOn = _coord.Engine.IsLightingEnabled;
        string statusText = isLightingOn ? "● Lighting On" : "○ Lighting Off";
        if (_coord.Automation.IsGoodNightActive) statusText = "☾ Good Night Active";

        TrayStatusItem.Text = statusText;
        TrayIcon.ToolTipText = $"XenRGB - {statusText.Replace("● ", "").Replace("○ ", "")}";
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_isExiting) return;

        if (_coord.ConfigService.Settings.MinimizeToTrayOnClose)
        {
            args.Cancel = true;
            sender.Hide();
            TrayIcon.ToolTipText = "XenRGB - Running in background";
        }
    }

    private void RestoreWindow()
    {
        var windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Show();
        if (appWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }
        Activate();
        SetForegroundWindow(_hwnd);
    }

    private void TrayTurnOn()
    {
        _coord.Automation.TurnOn();
        UpdateTrayStatus();
    }

    private void TrayTurnOff()
    {
        _coord.Automation.TurnOff();
        UpdateTrayStatus();
    }

    private void TrayGoodNight()
    {
        if (_coord.Automation.IsGoodNightActive)
            _coord.Automation.TurnOn();
        else
            _coord.Automation.GoodNight();
        UpdateTrayStatus();
    }

    private void TrayExit()
    {
        _isExiting = true;
        try { TrayIcon?.Dispose(); } catch { }
        try { _coord.Dispose(); } catch { }
        try { Close(); } catch { }
        try { Application.Current.Exit(); } catch { }
        Environment.Exit(0);
    }

    private IntPtr WindowSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        const uint WM_POWERBROADCAST = 0x0218;
        const uint WM_GETMINMAXINFO = 0x0024;

        if (uMsg == WM_GETMINMAXINFO)
        {
            var minMaxInfo = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            uint dpi = GetDpiForWindow(hWnd);
            float scale = (dpi == 0 ? 96f : dpi) / 96f;
            minMaxInfo.ptMinTrackSize.X = (int)(1560 * scale);
            minMaxInfo.ptMinTrackSize.Y = (int)(1090 * scale);
            Marshal.StructureToPtr(minMaxInfo, lParam, false);
            return IntPtr.Zero;
        }

        if (uMsg == WM_POWERBROADCAST)
        {
            _coord.MonitorProvider.ProcessPowerBroadcastMessage(wParam, lParam);
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private delegate IntPtr SUBCLASSPROC(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public System.Drawing.Point ptReserved;
        public System.Drawing.Point ptMaxSize;
        public System.Drawing.Point ptMaxPosition;
        public System.Drawing.Point ptMinTrackSize;
        public System.Drawing.Point ptMaxTrackSize;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
