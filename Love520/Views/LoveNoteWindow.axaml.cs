using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace Love520.Views;

/// <summary>
/// 一张便利贴弹窗。透明窗体 + 内部 170×100 卡片(带 BoxShadow + 可旋转的 RotateTransform)。
/// 状态(位置 / 速度 / 角度)由 <see cref="ExplosionRunner"/> 的 NoteState 统一管理,这里只暴露 setter。
/// </summary>
public partial class LoveNoteWindow : Window
{
    private RotateTransform? _rotate;

    public LoveNoteWindow()
    {
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void EnsureRotate()
    {
        if (_rotate != null) return;
        var card = this.FindControl<Border>("Card");
        if (card?.RenderTransform is RotateTransform rt) _rotate = rt;
    }

    public void SetContent(string message, Color stripColor)
    {
        var strip = this.FindControl<Border>("StripBorder");
        var text = this.FindControl<TextBlock>("MessageText");
        if (strip != null) strip.Background = new SolidColorBrush(stripColor);
        if (text != null) text.Text = message;
    }

    /// <summary>设置桌面像素位置。</summary>
    public void MoveTo(double x, double y)
    {
        Position = new PixelPoint((int)x, (int)y);
    }

    /// <summary>设置内部卡片旋转角度(度)。</summary>
    public void SetRotation(double angleDeg)
    {
        EnsureRotate();
        if (_rotate != null) _rotate.Angle = angleDeg;
    }
}
