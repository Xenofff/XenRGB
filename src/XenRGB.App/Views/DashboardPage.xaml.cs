using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using XenRGB.App.Services;
using XenRGB.Core.Canvas;
using XenRGB.Core.Devices;
using XenRGB.SDK;

namespace XenRGB.App.Views;

public sealed partial class DashboardPage : Page
{
    private readonly AppCoordinator _coord = AppCoordinator.Instance;
    private readonly DispatcherTimer _ledRefreshTimer = new();
    private bool _isInitializing = true;

    private CanvasDevicePlacement? _selectedPlacement;
    private bool _isDragging;
    private Point _dragStartPos;
    private float _origPlacementX;
    private float _origPlacementY;

    // Fast cache of LED brushes for zero-allocation 30 FPS UI animation
    private readonly List<(SolidColorBrush Brush, int LedIndex, string DeviceId)> _activeLedBrushes = new();
    private readonly List<SolidColorBrush> _ambientStripBrushes = new();
    private readonly Dictionary<string, Border> _placementContainers = new();

    public DashboardPage()
    {
        InitializeComponent();

        _coord.StateChanged += OnCoordinatorStateChanged;
        _coord.DevicesChanged += OnCoordinatorDevicesChanged;
        _coord.Canvas.CanvasChanged += OnCanvasChanged;

        // 30 FPS UI preview while the dashboard is active
        _ledRefreshTimer.Interval = TimeSpan.FromMilliseconds(33);
        _ledRefreshTimer.Tick += OnLedRefreshTick;

        Loaded += OnPageLoaded;
        Unloaded += OnPageUnloaded;
    }

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        UpdateStatusUi();
        UpdateEffectChips();
        RebuildCanvasVisuals();
        _ledRefreshTimer.Start();
        _isInitializing = false;
    }

    private void OnPageUnloaded(object sender, RoutedEventArgs e)
    {
        _ledRefreshTimer.Stop();
    }

    private void OnCoordinatorStateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateStatusUi();
            UpdateEffectChips();
        });
    }

    private void OnCoordinatorDevicesChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RebuildCanvasVisuals);
    }

    private void OnCanvasChanged(object? sender, EventArgs e)
    {
        if (!_isDragging)
        {
            DispatcherQueue.TryEnqueue(RebuildCanvasVisuals);
        }
    }

    private void UpdateStatusUi()
    {
        bool isActive = _coord.Engine.IsLightingEnabled;
        if (_coord.Automation.IsGoodNightActive)
        {
            StatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 139, 92, 246));
            StatusText.Text = "Good Night Mode (Lighting Off)";
        }
        else if (isActive)
        {
            StatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 16, 185, 129));
            StatusText.Text = "Lighting Active";
        }
        else
        {
            StatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 156, 163, 175));
            StatusText.Text = _coord.Automation.StatusDescription;
        }

        ActiveEffectText.Text = $"Effect: {_coord.Engine.ActiveEffect?.Name ?? "None"}";
        MasterBrightnessSlider.Value = _coord.Engine.MasterBrightness * 100f;
        BrightnessLabel.Text = $"{(int)(_coord.Engine.MasterBrightness * 100f)}%";
    }

    private void UpdateEffectChips()
    {
        EffectChipsPanel.Children.Clear();

        var effects = _coord.Effects.AllEffects;
        var activeEffect = _coord.Engine.ActiveEffect;

        foreach (var effect in effects)
        {
            bool isCurrent = activeEffect != null && string.Equals(activeEffect.Id, effect.Id, StringComparison.OrdinalIgnoreCase);

            var chip = new Button
            {
                Content = effect.Name,
                Tag = effect.Id,
                FontSize = 12,
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 5, 14, 5),
                Margin = new Thickness(0, 0, 4, 0),
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal
            };

            if (isCurrent)
            {
                chip.Background = new SolidColorBrush(Color.FromArgb(255, 16, 36, 56));
                chip.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0, 240, 255));
                chip.BorderThickness = new Thickness(1.5);
                chip.Foreground = new SolidColorBrush(Colors.White);
            }
            else
            {
                chip.Background = new SolidColorBrush(Color.FromArgb(255, 17, 22, 34));
                chip.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 33, 42, 62));
                chip.BorderThickness = new Thickness(1);
                chip.Foreground = new SolidColorBrush(Color.FromArgb(255, 140, 154, 178));
            }

            chip.Click += (s, e) =>
            {
                if (s is Button btn && btn.Tag is string effectId)
                {
                    var chosen = _coord.Effects.GetEffect(effectId);
                    if (chosen != null)
                    {
                        _coord.Engine.ActiveEffect = chosen;
                        UpdateEffectChips();
                        UpdateStatusUi();
                    }
                }
            };

            EffectChipsPanel.Children.Add(chip);
        }
    }

    private void RebuildCanvasVisuals()
    {
        SpatialSurface.Children.Clear();
        GridCanvas.Children.Clear();
        AmbientStripCanvas.Children.Clear();
        _activeLedBrushes.Clear();
        _ambientStripBrushes.Clear();
        _placementContainers.Clear();

        double canvasWidth = SpatialSurface.ActualWidth > 0 ? SpatialSurface.ActualWidth : 880;
        double canvasHeight = SpatialSurface.ActualHeight > 0 ? SpatialSurface.ActualHeight : 480;

        // 1. Draw Subtle Background Grid
        DrawGrid(canvasWidth, canvasHeight);

        // 2. Draw Top Ambient Desk Strip
        DrawAmbientStrip(canvasWidth);

        // 3. Render Devices with authentic layouts and individual LEDs
        foreach (var placement in _coord.Canvas.Placements)
        {
            var device = _coord.AllDevices.FirstOrDefault(d => d.Id == placement.DeviceId);
            if (device == null) continue;

            double w = Math.Max(placement.Width * canvasWidth, 140);
            double h = Math.Max(placement.Height * canvasHeight, 100);
            double x = (placement.X * canvasWidth) - (w / 2.0);
            double y = (placement.Y * canvasHeight) - (h / 2.0);

            bool isSelected = placement == _selectedPlacement;

            var container = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(210, 13, 17, 26)),
                BorderBrush = isSelected
                    ? new SolidColorBrush(Color.FromArgb(255, 0, 240, 255))
                    : new SolidColorBrush(Color.FromArgb(140, 31, 40, 62)),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                Tag = placement
            };

            var deviceCanvas = new Canvas
            {
                Width = w,
                Height = h
            };

            // Build individual LED elements
            PopulateDeviceLeds(device, deviceCanvas, w, h);

            container.Child = deviceCanvas;

            // Rotation
            if (Math.Abs(placement.RotationDegrees) > 0.01f)
            {
                container.RenderTransformOrigin = new Point(0.5, 0.5);
                container.RenderTransform = new RotateTransform { Angle = placement.RotationDegrees };
            }

            Canvas.SetLeft(container, Math.Clamp(x, 0, canvasWidth - w));
            Canvas.SetTop(container, Math.Clamp(y, 0, canvasHeight - h));

            SpatialSurface.Children.Add(container);
            _placementContainers[placement.DeviceId] = container;
        }
    }

    private void DrawGrid(double width, double height)
    {
        var gridStroke = new SolidColorBrush(Color.FromArgb(25, 255, 255, 255));

        for (double x = 40; x < width; x += 40)
        {
            var line = new Line
            {
                X1 = x, Y1 = 0,
                X2 = x, Y2 = height,
                Stroke = gridStroke,
                StrokeThickness = 1
            };
            GridCanvas.Children.Add(line);
        }

        for (double y = 40; y < height; y += 40)
        {
            var line = new Line
            {
                X1 = 0, Y1 = y,
                X2 = width, Y2 = y,
                Stroke = gridStroke,
                StrokeThickness = 1
            };
            GridCanvas.Children.Add(line);
        }
    }

    private void DrawAmbientStrip(double width)
    {
        const int dotCount = 38;
        double startX = 40;
        double endX = width - 40;
        double step = (endX - startX) / (dotCount - 1);
        double y = 20;

        for (int i = 0; i < dotCount; i++)
        {
            var brush = new SolidColorBrush(Color.FromArgb(255, 40, 20, 60));
            var dot = new Ellipse
            {
                Width = 5,
                Height = 5,
                Fill = brush
            };
            Canvas.SetLeft(dot, startX + i * step - 2.5);
            Canvas.SetTop(dot, y - 2.5);
            AmbientStripCanvas.Children.Add(dot);
            _ambientStripBrushes.Add(brush);
        }
    }

    private void PopulateDeviceLeds(IRgbDevice device, Canvas canvas, double w, double h)
    {
        bool isKeyboard = device.DeviceType == RgbDeviceType.Keyboard ||
                          device.Name.Contains("keyboard", StringComparison.OrdinalIgnoreCase) ||
                          device.Name.Contains("origins", StringComparison.OrdinalIgnoreCase) ||
                          device.Name.Contains("alloy", StringComparison.OrdinalIgnoreCase);

        bool isMotherboard = device.DeviceType == RgbDeviceType.Motherboard ||
                             device.Name.Contains("mystic", StringComparison.OrdinalIgnoreCase) ||
                             device.Name.Contains("controller", StringComparison.OrdinalIgnoreCase);

        if (isKeyboard)
        {
            // Keyboard: Individual key caps layout
            double keyW = Math.Max(12, Math.Min(22, (w / 18.0) - 2));
            double keyH = Math.Max(12, Math.Min(22, (h / 6.5) - 2));

            foreach (var led in device.LedCoordinates)
            {
                double lx = led.LocalX * (w - keyW - 8) + (keyW / 2) + 4;
                double ly = led.LocalY * (h - keyH - 8) + (keyH / 2) + 4;

                var brush = new SolidColorBrush(Color.FromArgb(255, 30, 20, 45));
                var keyCap = new Border
                {
                    Width = keyW,
                    Height = keyH,
                    CornerRadius = new CornerRadius(3),
                    Background = brush,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                    BorderThickness = new Thickness(0.5)
                };

                Canvas.SetLeft(keyCap, lx - keyW / 2);
                Canvas.SetTop(keyCap, ly - keyH / 2);
                canvas.Children.Add(keyCap);

                _activeLedBrushes.Add((brush, led.Index, device.Id));
            }
        }
        else if (isMotherboard && device.LedCoordinates.Count >= 16)
        {
            // Motherboard / ARGB Fans: Concentric circular fan shroud rings
            int fanCount = 3;
            double fanSpacing = h / fanCount;
            double fanCenterX = w / 2;

            for (int f = 0; f < fanCount; f++)
            {
                double fanCenterY = (f + 0.5) * fanSpacing;
                double fanRadius = Math.Min(fanSpacing * 0.44, w * 0.44);

                // Outer fan ring
                var fanRing = new Ellipse
                {
                    Width = fanRadius * 2,
                    Height = fanRadius * 2,
                    Fill = new SolidColorBrush(Color.FromArgb(80, 10, 14, 22)),
                    Stroke = new SolidColorBrush(Color.FromArgb(70, 31, 40, 62)),
                    StrokeThickness = 1
                };
                Canvas.SetLeft(fanRing, fanCenterX - fanRadius);
                Canvas.SetTop(fanRing, fanCenterY - fanRadius);
                canvas.Children.Add(fanRing);

                // Inner hub
                var innerHub = new Ellipse
                {
                    Width = fanRadius * 0.7,
                    Height = fanRadius * 0.7,
                    Fill = new SolidColorBrush(Color.FromArgb(120, 8, 10, 16)),
                    Stroke = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                    StrokeThickness = 0.5
                };
                Canvas.SetLeft(innerHub, fanCenterX - (fanRadius * 0.35));
                Canvas.SetTop(innerHub, fanCenterY - (fanRadius * 0.35));
                canvas.Children.Add(innerHub);
            }

            // Individual LED dots around fans
            foreach (var led in device.LedCoordinates)
            {
                double lx = led.LocalX * (w - 16) + 8;
                double ly = led.LocalY * (h - 16) + 8;

                var brush = new SolidColorBrush(Color.FromArgb(255, 30, 20, 45));
                var dot = new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = brush
                };
                Canvas.SetLeft(dot, lx - 3.5);
                Canvas.SetTop(dot, ly - 3.5);
                canvas.Children.Add(dot);

                _activeLedBrushes.Add((brush, led.Index, device.Id));
            }
        }
        else
        {
            // Generic devices / Mouse / Strips: LED dots
            foreach (var led in device.LedCoordinates)
            {
                double lx = led.LocalX * (w - 16) + 8;
                double ly = led.LocalY * (h - 16) + 8;

                var brush = new SolidColorBrush(Color.FromArgb(255, 30, 20, 45));
                var dot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = brush
                };
                Canvas.SetLeft(dot, lx - 4);
                Canvas.SetTop(dot, ly - 4);
                canvas.Children.Add(dot);

                _activeLedBrushes.Add((brush, led.Index, device.Id));
            }
        }
    }

    private void OnLedRefreshTick(object? sender, object e)
    {
        try
        {
            if (!_coord.Engine.IsLightingEnabled || Visibility != Visibility.Visible) return;

            // Live FPS metric
            FpsMetricText.Text = $"{_coord.Engine.CurrentFps:F1}";

            // 1. Update physical device LED colors
            foreach (var dev in _coord.AllDevices)
            {
                if (dev.CurrentColors == null || dev.CurrentColors.Length == 0) continue;
                var colors = dev.CurrentColors;

                for (int i = 0; i < _activeLedBrushes.Count; i++)
                {
                    var item = _activeLedBrushes[i];
                    if (string.Equals(item.DeviceId, dev.Id, StringComparison.OrdinalIgnoreCase) && item.LedIndex < colors.Length)
                    {
                        var c = colors[item.LedIndex];
                        item.Brush.Color = Color.FromArgb(255, c.R, c.G, c.B);
                    }
                }
            }

            // 2. Update ambient strip preview from active effect
            var activeEffect = _coord.Engine.ActiveEffect;
            if (activeEffect != null && _ambientStripBrushes.Count > 0)
            {
                double time = _coord.Engine.RenderedFrames / 15.0;
                for (int i = 0; i < _ambientStripBrushes.Count; i++)
                {
                    float normX = (float)i / (_ambientStripBrushes.Count - 1);
                    var rgb = activeEffect.Evaluate(new Point2D(normX, 0.05f), time);
                    _ambientStripBrushes[i].Color = Color.FromArgb(255, rgb.R, rgb.G, rgb.B);
                }
            }
        }
        catch
        {
            // Ignore transient render tick errors
        }
    }

    private void SpatialSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RebuildCanvasVisuals();
    }

    private void SpatialSurface_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(SpatialSurface);
        Border? hit = null;
        var elem = e.OriginalSource as FrameworkElement;
        while (elem != null)
        {
            if (elem is Border b && b.Tag is CanvasDevicePlacement)
            {
                hit = b;
                break;
            }
            elem = VisualTreeHelper.GetParent(elem) as FrameworkElement;
        }

        if (hit != null && hit.Tag is CanvasDevicePlacement placement)
        {
            _selectedPlacement = placement;
            _isDragging = true;
            _dragStartPos = pt.Position;
            _origPlacementX = placement.X;
            _origPlacementY = placement.Y;

            SpatialSurface.CapturePointer(e.Pointer);
            UpdateInspector();

            foreach (var (devId, container) in _placementContainers)
            {
                bool isTarget = string.Equals(devId, placement.DeviceId, StringComparison.OrdinalIgnoreCase);
                container.BorderBrush = isTarget
                    ? new SolidColorBrush(Color.FromArgb(255, 0, 240, 255))
                    : new SolidColorBrush(Color.FromArgb(140, 31, 40, 62));
                container.BorderThickness = new Thickness(isTarget ? 2 : 1);
            }
            e.Handled = true;
        }
        else
        {
            _selectedPlacement = null;
            UpdateInspector();
            RebuildCanvasVisuals();
        }
    }

    private void SpatialSurface_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || _selectedPlacement == null) return;

        var pt = e.GetCurrentPoint(SpatialSurface);
        double canvasWidth = SpatialSurface.ActualWidth > 0 ? SpatialSurface.ActualWidth : 880;
        double canvasHeight = SpatialSurface.ActualHeight > 0 ? SpatialSurface.ActualHeight : 480;

        double deltaX = (pt.Position.X - _dragStartPos.X) / canvasWidth;
        double deltaY = (pt.Position.Y - _dragStartPos.Y) / canvasHeight;

        _selectedPlacement.X = (float)Math.Clamp(_origPlacementX + deltaX, 0.05, 0.95);
        _selectedPlacement.Y = (float)Math.Clamp(_origPlacementY + deltaY, 0.05, 0.95);

        double w = Math.Max(_selectedPlacement.Width * canvasWidth, 140);
        double h = Math.Max(_selectedPlacement.Height * canvasHeight, 100);
        double newLeft = (_selectedPlacement.X * canvasWidth) - (w / 2.0);
        double newTop = (_selectedPlacement.Y * canvasHeight) - (h / 2.0);

        if (_placementContainers.TryGetValue(_selectedPlacement.DeviceId, out var container))
        {
            Canvas.SetLeft(container, Math.Clamp(newLeft, 0, canvasWidth - w));
            Canvas.SetTop(container, Math.Clamp(newTop, 0, canvasHeight - h));
        }

        UpdateInspectorSliders();
        _coord.Canvas.AddOrUpdatePlacement(_selectedPlacement);
    }

    private void SpatialSurface_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            SpatialSurface.ReleasePointerCapture(e.Pointer);
            if (_selectedPlacement != null)
            {
                _coord.Canvas.AddOrUpdatePlacement(_selectedPlacement);
            }
        }
    }

    private void UpdateInspector()
    {
        if (_selectedPlacement == null)
        {
            InspectorPanel.Visibility = Visibility.Collapsed;
            return;
        }

        InspectorPanel.Visibility = Visibility.Visible;
        SelectedDeviceName.Text = _selectedPlacement.DeviceName;

        var dev = _coord.AllDevices.FirstOrDefault(d => d.Id == _selectedPlacement.DeviceId);
        SelectedDeviceDetails.Text = $"{dev?.DeviceType.ToString() ?? "Device"} • {dev?.LedCoordinates.Count ?? 0} LEDs";

        UpdateInspectorSliders();
    }

    private void UpdateInspectorSliders()
    {
        if (_selectedPlacement == null) return;

        _isInitializing = true;
        SliderPosX.Value = _selectedPlacement.X * 100f;
        SliderPosY.Value = _selectedPlacement.Y * 100f;
        SliderRotation.Value = _selectedPlacement.RotationDegrees;
        _isInitializing = false;
    }

    private void SliderPosition_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_isInitializing || _selectedPlacement == null) return;

        _selectedPlacement.X = (float)(SliderPosX.Value / 100.0);
        _selectedPlacement.Y = (float)(SliderPosY.Value / 100.0);
        _coord.Canvas.AddOrUpdatePlacement(_selectedPlacement);
        RebuildCanvasVisuals();
    }

    private void SliderRotation_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_isInitializing || _selectedPlacement == null) return;

        _selectedPlacement.RotationDegrees = (float)SliderRotation.Value;
        _coord.Canvas.AddOrUpdatePlacement(_selectedPlacement);

        if (_placementContainers.TryGetValue(_selectedPlacement.DeviceId, out var container))
        {
            container.RenderTransformOrigin = new Point(0.5, 0.5);
            container.RenderTransform = new RotateTransform { Angle = _selectedPlacement.RotationDegrees };
        }
    }

    private void RemoveSelectedDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPlacement != null)
        {
            _coord.Canvas.RemovePlacement(_selectedPlacement.DeviceId);
            _selectedPlacement = null;
            UpdateInspector();
            RebuildCanvasVisuals();
        }
    }

    private void ResetLayout_Click(object sender, RoutedEventArgs e)
    {
        _coord.Canvas.Clear();
        float offset = 0.25f;
        foreach (var dev in _coord.AllDevices)
        {
            var p = new CanvasDevicePlacement
            {
                DeviceId = dev.Id,
                DeviceName = dev.Name,
                X = offset,
                Y = 0.5f,
                Width = dev.DeviceType == RgbDeviceType.Keyboard ? 0.45f : 0.22f,
                Height = dev.DeviceType == RgbDeviceType.Keyboard ? 0.35f : 0.35f
            };
            _coord.Canvas.AddOrUpdatePlacement(p);
            offset += 0.3f;
        }
        RebuildCanvasVisuals();
    }

    private async void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        _coord.ConfigService.ActiveProfile.Placements = _coord.Canvas.Placements.ToList();
        await _coord.ConfigService.SaveAsync();
    }

    private void TurnOnButton_Click(object sender, RoutedEventArgs e)
    {
        _coord.Automation.TurnOn();
    }

    private void TurnOffButton_Click(object sender, RoutedEventArgs e)
    {
        _coord.Automation.TurnOff();
    }

    private void GoodNightButton_Click(object sender, RoutedEventArgs e)
    {
        _coord.Automation.GoodNight();
    }

    private void MasterBrightnessSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_isInitializing) return;
        _coord.Engine.MasterBrightness = (float)(MasterBrightnessSlider.Value / 100.0);
        BrightnessLabel.Text = $"{(int)MasterBrightnessSlider.Value}%";
    }
}
