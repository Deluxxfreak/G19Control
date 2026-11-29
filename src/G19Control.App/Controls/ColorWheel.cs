using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using G19Control.App.Localization;
using G19Control.Core.Lcd;

namespace G19Control.App.Controls;

/// <summary>
/// Compact HSV colour wheel: the angle selects the hue, the distance from the centre selects the
/// saturation, and the slider below the wheel selects the value. The host quantises the committed
/// colour to RGB565 before sending it to the display.
/// </summary>
public sealed class ColorWheel : UserControl
{
    private const int Size = 160;
    private const double Radius = Size / 2.0 - 6.0;
    private const double Center = Size / 2.0;

    private readonly WriteableBitmap _bitmap = new(Size, Size, 96, 96, PixelFormats.Bgra32, null);
    // A Canvas has no hit-test area without a Background. The image and the selector are
    // deliberately transparent to hit testing, so this transparent brush is what makes the
    // wheel receive MouseLeftButtonDown/Move/Up.
    private readonly Canvas _surface = new()
    {
        Width = Size,
        Height = Size,
        Background = Brushes.Transparent,
        Focusable = true,
    };
    private readonly Image _image;
    private readonly Ellipse _selector = new()
    {
        Width = 14,
        Height = 14,
        Stroke = Brushes.White,
        StrokeThickness = 2,
        Fill = Brushes.Transparent,
        IsHitTestVisible = false,
    };
    private readonly Slider _value = new()
    {
        Minimum = 0,
        Maximum = 1,
        TickFrequency = 0.01,
        Margin = new Thickness(0, 6, 0, 4),
        ToolTip = UiLanguage.T("Helligkeit der Farbe"),
    };
    private readonly Border _swatch = new()
    {
        Height = 18,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0x4C, 0x56)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3),
    };

    private double _hue;
    private double _saturation;
    private double _brightness = 1;
    private bool _suppressEvents;
    private bool _dragging;

    public ColorWheel()
    {
        _image = new Image
        {
            Width = Size,
            Height = Size,
            Stretch = Stretch.Fill,
            Source = _bitmap,
            IsHitTestVisible = false,
        };

        _surface.Children.Add(_image);
        _surface.Children.Add(_selector);
        _surface.MouseLeftButtonDown += OnSurfaceDown;
        _surface.MouseMove += OnSurfaceMove;
        _surface.MouseLeftButtonUp += OnSurfaceUp;
        _surface.KeyDown += OnSurfaceKeyDown;
        _surface.KeyUp += OnSurfaceKeyUp;

        _value.ValueChanged += OnValueChanged;
        _value.PreviewMouseLeftButtonUp += (_, _) => Commit();
        _value.KeyUp += OnValueKeyUp;

        var panel = new StackPanel();
        panel.Children.Add(_surface);
        panel.Children.Add(_value);
        panel.Children.Add(_swatch);
        Content = panel;

        SetColor(Color.FromRgb(0x7E, 0x00, 0x15));
    }

    /// <summary>Fires once when the user finishes a wheel, slider or keyboard selection.</summary>
    public event Action<Color>? ColorChanged;

    /// <summary>Currently previewed colour, before RGB565 quantisation.</summary>
    public Color SelectedColor { get; private set; }

    /// <summary>Sets the wheel from a host colour without emitting <see cref="ColorChanged"/>.</summary>
    public void SetColor(Color color, bool raiseEvent = false)
    {
        var hsv = HsvColor.FromRgb(color.R, color.G, color.B);
        _suppressEvents = true;
        _hue = hsv.Hue;
        _saturation = hsv.Saturation;
        _brightness = hsv.Value;
        _value.Value = _brightness;
        RenderWheel();
        UpdateSelection();
        _suppressEvents = false;

        if (raiseEvent)
            Commit();
    }

    private void OnSurfaceDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        _dragging = true;
        _surface.CaptureMouse();
        _surface.Focus();
        UpdateFromPoint(e.GetPosition(_surface), commit: false);
    }

    private void OnSurfaceMove(object sender, MouseEventArgs e)
    {
        if (_dragging)
            UpdateFromPoint(e.GetPosition(_surface), commit: false);
    }

    private void OnSurfaceUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;

        UpdateFromPoint(e.GetPosition(_surface), commit: true);
        _dragging = false;
        if (_surface.IsMouseCaptured)
            _surface.ReleaseMouseCapture();
    }

    private void OnSurfaceKeyDown(object sender, KeyEventArgs e)
    {
        var stepHue = e.Key == Key.Left ? -5 : e.Key == Key.Right ? 5 : 0;
        var stepSaturation = e.Key == Key.Down ? -0.05 : e.Key == Key.Up ? 0.05 : 0;
        if (stepHue == 0 && stepSaturation == 0)
            return;

        _hue = ((_hue + stepHue) % 360 + 360) % 360;
        _saturation = Math.Clamp(_saturation + stepSaturation, 0, 1);
        UpdateSelection();
        e.Handled = true;
    }

    private void OnSurfaceKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            Commit();
    }

    private void OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents)
            return;

        _brightness = e.NewValue;
        RenderWheel();
        UpdateSelection();
    }

    private void OnValueKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End
            or Key.PageUp or Key.PageDown)
            Commit();
    }

    private void UpdateFromPoint(Point point, bool commit)
    {
        var dx = point.X - Center;
        var dy = point.Y - Center;
        var distance = Math.Min(Math.Sqrt(dx * dx + dy * dy), Radius);

        _hue = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
        _saturation = distance / Radius;
        UpdateSelection();

        if (commit)
            Commit();
    }

    private void UpdateSelection()
    {
        var (r, g, b) = HsvColor.ToRgb(_hue, _saturation, _brightness);
        SelectedColor = Color.FromRgb(r, g, b);
        _swatch.Background = new SolidColorBrush(SelectedColor);

        var angle = _hue * Math.PI / 180;
        Canvas.SetLeft(_selector, Center + Math.Cos(angle) * _saturation * Radius - _selector.Width / 2);
        Canvas.SetTop(_selector, Center + Math.Sin(angle) * _saturation * Radius - _selector.Height / 2);
    }

    private void Commit()
    {
        if (!_suppressEvents)
            ColorChanged?.Invoke(SelectedColor);
    }

    private void RenderWheel()
    {
        var pixels = new int[Size * Size];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var dx = x - Center;
                var dy = y - Center;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                if (distance > Radius)
                    continue;

                var hue = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
                var saturation = distance / Radius;
                var (r, g, b) = HsvColor.ToRgb(hue, saturation, _brightness);
                pixels[y * Size + x] = unchecked((int)HsvColor.ToBgra32(r, g, b));
            }
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, Size, Size), pixels, Size * 4, 0);
    }
}
