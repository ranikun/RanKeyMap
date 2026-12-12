using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using KeyMapADB.Core;
using KeyMapADB.ViewModels;
using Microsoft.Win32;

namespace KeyMapADB.Views;

public partial class EditorPage : UserControl
{
    private MainViewModel? _vm;
    private bool _fitToWindow = true;
    private double _zoom = 1;
    private bool _zoomQueued;

    public EditorPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm = DataContext as MainViewModel;
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged += VmOnPropertyChanged;
        _vm.Editor.PropertyChanged += EditorOnPropertyChanged;
        ApplyZoom();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged -= VmOnPropertyChanged;
        _vm.Editor.PropertyChanged -= EditorOnPropertyChanged;
        _vm = null;
    }

    private void VmOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Screenshot) or nameof(MainViewModel.SelectedProfile))
        {
            _fitToWindow = true;
            ApplyZoom();
        }
    }

    private void EditorOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MappingEditorViewModel.XText) or nameof(MappingEditorViewModel.YText)
            or nameof(MappingEditorViewModel.EditingId))
        {
            DrawMarkers();
        }
    }

    private void OnScreenshotClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm?.Screenshot is null || ShotImage.ActualWidth <= 1 || ShotImage.ActualHeight <= 1)
        {
            return;
        }

        var point = e.GetPosition(ShotImage);
        var x = (int)Math.Round(point.X / ShotImage.ActualWidth * _vm.ScreenshotWidth);
        var y = (int)Math.Round(point.Y / ShotImage.ActualHeight * _vm.ScreenshotHeight);
        x = Math.Clamp(x, 0, Math.Max(0, _vm.ScreenshotWidth - 1));
        y = Math.Clamp(y, 0, Math.Max(0, _vm.ScreenshotHeight - 1));
        _vm.Editor.SetCoordinate(x, y);
        DrawMarkers();
    }

    private void OnZoomChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || ZoomCombo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var tag = item.Tag?.ToString() ?? "fit";
        _fitToWindow = tag == "fit";
        if (!_fitToWindow && double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var zoom))
        {
            _zoom = zoom;
        }

        ApplyZoom();
    }

    private void OnShotScrollSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_fitToWindow)
        {
            QueueApplyZoom();
        }
    }

    private void QueueApplyZoom()
    {
        if (_zoomQueued)
        {
            return;
        }

        _zoomQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _zoomQueued = false;
            ApplyZoom();
        }));
    }

    private void ApplyZoom()
    {
        if (_vm?.Screenshot is null)
        {
            ShotHost.Visibility = Visibility.Collapsed;
            return;
        }

        ShotHost.Visibility = Visibility.Visible;
        if (_fitToWindow)
        {
            var viewportWidth = Math.Max(200, ShotScroll.ViewportWidth - 28);
            var viewportHeight = Math.Max(260, ShotScroll.ViewportHeight - 28);
            _zoom = Math.Min(1d, Math.Min(viewportWidth / _vm.ScreenshotWidth, viewportHeight / _vm.ScreenshotHeight));
            _zoom = Math.Clamp(_zoom, 0.12, 1d);
        }

        var width = Math.Max(1, _vm.ScreenshotWidth * _zoom);
        var height = Math.Max(1, _vm.ScreenshotHeight * _zoom);
        ShotHost.Width = width;
        ShotHost.Height = height;
        ShotImage.Width = width;
        ShotImage.Height = height;
        MarkerCanvas.Width = width;
        MarkerCanvas.Height = height;
        DrawMarkers();
    }

    private void DrawMarkers()
    {
        MarkerCanvas.Children.Clear();
        if (_vm?.Screenshot is null || ShotHost.Width <= 1)
        {
            return;
        }

        var sx = ShotHost.Width / _vm.ScreenshotWidth;
        var sy = ShotHost.Height / _vm.ScreenshotHeight;
        var accent = (Brush)(Application.Current.TryFindResource("AccentBrush") ?? Brushes.DeepSkyBlue);
        var muted = (Brush)(Application.Current.TryFindResource("TextMutedBrush") ?? Brushes.Gray);
        var warning = (Brush)(Application.Current.TryFindResource("WarningBrush") ?? Brushes.Gold);
        var surface = (Brush)(Application.Current.TryFindResource("SurfaceBrush") ?? Brushes.Black);
        var text = (Brush)(Application.Current.TryFindResource("TextBrush") ?? Brushes.White);
        var danger = (Brush)(Application.Current.TryFindResource("DangerBrush") ?? Brushes.Red);

        if (_vm.SelectedProfile is not null)
        {
            foreach (var mapping in _vm.SelectedProfile.Mappings)
            {
                var x = mapping.X * sx;
                var y = mapping.Y * sy;
                var isEditingTarget = !_vm.Editor.IsNew && mapping.Id == _vm.Editor.EditingId;
                var ringColor = !mapping.Enabled ? muted : isEditingTarget ? warning : accent;

                var ring = new Ellipse
                {
                    Width = isEditingTarget ? 30 : 24,
                    Height = isEditingTarget ? 30 : 24,
                    Stroke = ringColor,
                    StrokeThickness = isEditingTarget ? 2.4 : 1.7,
                    Fill = new SolidColorBrush(Color.FromArgb(46, 92, 200, 255)),
                    ToolTip = $"{mapping.Name}\n{mapping.KeyDisplay} → ({mapping.X}, {mapping.Y})\n{mapping.DetailText}"
                };
                Canvas.SetLeft(ring, x - ring.Width / 2);
                Canvas.SetTop(ring, y - ring.Height / 2);
                MarkerCanvas.Children.Add(ring);

                var label = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(230, 17, 22, 31)),
                    BorderBrush = ringColor,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 2, 5, 2),
                    Child = new TextBlock
                    {
                        Text = mapping.KeyDisplay,
                        Foreground = ringColor,
                        FontSize = 9.5,
                        FontFamily = (FontFamily)(Application.Current.TryFindResource("MonoFont") ?? new FontFamily("Consolas"))
                    }
                };
                Canvas.SetLeft(label, Math.Min(x + 13, Math.Max(0, ShotHost.Width - 42)));
                Canvas.SetTop(label, Math.Max(0, y - 30));
                MarkerCanvas.Children.Add(label);
            }
        }

        if (int.TryParse(_vm.Editor.XText, out var ex) && int.TryParse(_vm.Editor.YText, out var ey))
        {
            if (ex >= 0 && ey >= 0 && ex < _vm.ScreenshotWidth && ey < _vm.ScreenshotHeight)
            {
                var x = ex * sx;
                var y = ey * sy;
                var hLine = new Line
                {
                    X1 = 0, X2 = ShotHost.Width, Y1 = y, Y2 = y,
                    Stroke = accent, StrokeThickness = 1, Opacity = 0.62,
                    StrokeDashArray = new DoubleCollection { 4, 3 }
                };
                var vLine = new Line
                {
                    X1 = x, X2 = x, Y1 = 0, Y2 = ShotHost.Height,
                    Stroke = accent, StrokeThickness = 1, Opacity = 0.62,
                    StrokeDashArray = new DoubleCollection { 4, 3 }
                };
                MarkerCanvas.Children.Add(hLine);
                MarkerCanvas.Children.Add(vLine);

                var dot = new Ellipse
                {
                    Width = 10, Height = 10, Fill = accent, Stroke = surface, StrokeThickness = 2
                };
                Canvas.SetLeft(dot, x - 5);
                Canvas.SetTop(dot, y - 5);
                MarkerCanvas.Children.Add(dot);

                var label = new Border
                {
                    Background = surface,
                    BorderBrush = accent,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 3, 6, 3),
                    Child = new TextBlock
                    {
                        Text = $"{ex}, {ey}",
                        Foreground = text,
                        FontFamily = (FontFamily)(Application.Current.TryFindResource("MonoFont") ?? new FontFamily("Consolas")),
                        FontSize = 10
                    }
                };
                Canvas.SetLeft(label, Math.Min(x + 10, Math.Max(0, ShotHost.Width - 70)));
                Canvas.SetTop(label, Math.Min(y + 10, Math.Max(0, ShotHost.Height - 26)));
                MarkerCanvas.Children.Add(label);

                var selected = new Ellipse
                {
                    Width = 34, Height = 34, Stroke = warning, StrokeThickness = 1.4, Opacity = 0.8
                };
                Canvas.SetLeft(selected, x - 17);
                Canvas.SetTop(selected, y - 17);
                MarkerCanvas.Children.Add(selected);
            }
        }
    }

    private void OnSaveScreenshotClick(object sender, RoutedEventArgs e)
    {
        if (_vm?.Screenshot is null)
        {
            _vm?.ShowToast("当前没有可保存的截图。", ToastKind.Warning);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "保存 Android 截图",
            Filter = "PNG 图片 (*.png)|*.png",
            FileName = $"android-{DateTime.Now:yyyyMMdd-HHmmss}.png"
        };
        if (dialog.ShowDialog() == true)
        {
            _vm.SaveScreenshot(dialog.FileName);
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        _vm?.Navigate("mappings");
    }
}