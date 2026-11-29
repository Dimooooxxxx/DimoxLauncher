using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using DimoxLauncher.Localization;
using DimoxLauncher.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DimoxLauncher.Views;

public partial class IconCropWindow : Window
{
    private const double ViewportSize = 300;
    private readonly string _sourcePath;
    private readonly IconService _icons;
    private Bitmap? _bitmap;
    private double _zoom = 1;
    private double _offsetX;
    private double _offsetY;
    private bool _dragging;
    private Point _dragStart;
    private double _dragOffsetX;
    private double _dragOffsetY;

    public IconCropWindow(string sourcePath, IconService icons)
    {
        _sourcePath = sourcePath;
        _icons = icons;
        InitializeComponent();
        Opened += OnOpened;
        Closed += OnClosed;
    }

    /// <summary>Design-time / runtime-loader constructor. The real window is created with a source image.</summary>
    public IconCropWindow()
        : this(string.Empty, App.Services.GetRequiredService<IconService>())
    {
    }

    public IconCropResult? Result { get; private set; }

    private void OnOpened(object? sender, EventArgs e)
    {
        try
        {
            _bitmap = new Bitmap(_sourcePath);
            CropView.Source = _bitmap;
            SourceText.Text = Path.GetFileName(_sourcePath);
            DimensionsText.Text = Loc.F("Crop.Pixels", _bitmap.PixelSize.Width, _bitmap.PixelSize.Height);
        }
        catch (Exception ex)
        {
            ErrorPanel.IsVisible = true;
            ErrorText.Text = Loc.F("Crop.OpenFailed", ex.Message);
            UseButton.IsEnabled = false;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        CropView.Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void CropView_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(CropView).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        _dragStart = e.GetPosition(CropView);
        _dragOffsetX = _offsetX;
        _dragOffsetY = _offsetY;
        e.Pointer.Capture(CropView);
        e.Handled = true;
    }

    private void CropView_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return;
        var position = e.GetPosition(CropView);
        _offsetX = _dragOffsetX + (position.X - _dragStart.X);
        _offsetY = _dragOffsetY + (position.Y - _dragStart.Y);
        ApplyTransform();
    }

    private void CropView_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
    }

    private void CropView_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var next = Math.Clamp(_zoom + e.Delta.Y * 0.12, 1, 4);
        _zoom = next;
        ZoomSlider.Value = next;
        ZoomText.Text = $"{next:0.00}×";
        ApplyTransform();
        e.Handled = true;
    }

    private void ZoomSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        _zoom = Math.Clamp(e.NewValue, 1, 4);
        if (ZoomText is not null)
            ZoomText.Text = $"{_zoom:0.00}×";
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        if (_bitmap is null) return;
        var scale = Math.Max(ViewportSize / _bitmap.PixelSize.Width, ViewportSize / _bitmap.PixelSize.Height) * _zoom;
        var displayedWidth = _bitmap.PixelSize.Width * scale;
        var displayedHeight = _bitmap.PixelSize.Height * scale;
        var maxX = Math.Max(0, (displayedWidth - ViewportSize) / 2);
        var maxY = Math.Max(0, (displayedHeight - ViewportSize) / 2);
        _offsetX = Math.Clamp(_offsetX, -maxX, maxX);
        _offsetY = Math.Clamp(_offsetY, -maxY, maxY);
        CropView.Zoom = _zoom;
        CropView.OffsetX = _offsetX;
        CropView.OffsetY = _offsetY;
    }

    private void ResetButton_Click(object? sender, RoutedEventArgs e)
    {
        _zoom = 1;
        _offsetX = 0;
        _offsetY = 0;
        ZoomSlider.Value = 1;
        ZoomText.Text = "1.00×";
        ApplyTransform();
    }

    private async void UseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_bitmap is null) return;
        ErrorPanel.IsVisible = false;
        UseButton.IsEnabled = false;
        try
        {
            var temporaryPath = await _icons.CreateTemporaryIconAsync(_sourcePath, _zoom, _offsetX, _offsetY,
                ViewportSize);
            Result = new IconCropResult(temporaryPath, Path.GetFileName(_sourcePath));
            Close();
        }
        catch (Exception ex)
        {
            ErrorPanel.IsVisible = true;
            ErrorText.Text = ex.Message;
        }
        finally
        {
            UseButton.IsEnabled = true;
        }
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();
}
