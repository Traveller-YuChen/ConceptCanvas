using System.ComponentModel;
using System.Windows;

namespace ConceptCanvas.TextEditor;

// Shared by all text tabs for the lifetime of the application.
public sealed class TextDisplaySettings : INotifyPropertyChanged
{
    public static TextDisplaySettings Current { get; } = new();
    public const int DefaultSize = 16;
    public const int MinSize = 10;
    public const int MinSideMargin = 12;
    public const int MaxSize = 40;
    public event PropertyChangedEventHandler? PropertyChanged;

    private int _size = DefaultSize;
    private bool _numbers = true;
    private int _left = 24, _right = 32, _vertical = 18;

    public int FontSize
    {
        get => _size;
        set => Set(ref _size, Math.Clamp(value, MinSize, MaxSize), nameof(FontSize));
    }

    public bool ShowNumbers
    {
        get => _numbers;
        set
        {
            if (_numbers == value) return;
            _numbers = value;
            PropertyChanged?.Invoke(this, new(nameof(ShowNumbers)));
        }
    }

    public int Left { get => _left; set => Set(ref _left, Math.Max(MinSideMargin, value), nameof(Left)); }
    public int Right { get => _right; set => Set(ref _right, Math.Max(MinSideMargin, value), nameof(Right)); }
    public int Vertical { get => _vertical; set => Set(ref _vertical, value, nameof(Vertical)); }
    public Thickness EditorMargin => new(Left, Vertical, 8, Vertical);
    public Thickness TextPadding => new(0, 0, Right, 0);

    private void Set(ref int field, int value, string name)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
        if (name == nameof(Right)) PropertyChanged?.Invoke(this, new(nameof(TextPadding)));
        if (name is nameof(Left) or nameof(Vertical)) PropertyChanged?.Invoke(this, new(nameof(EditorMargin)));
    }

    public void ResetMargins() => (Left, Right, Vertical) = (24, 32, 18);
}
