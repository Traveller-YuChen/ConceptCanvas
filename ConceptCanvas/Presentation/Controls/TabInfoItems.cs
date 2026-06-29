using System.Windows.Input;

namespace ConceptCanvas.Presentation.Controls
{
    /// <summary>
    /// Tab 信息面板项基类。不同派生类对应不同 UI 模板。
    /// </summary>
    public abstract class TabInfoItem
    {
    }

    public sealed class TextInfoItem : TabInfoItem
    {
        public string Text { get; set; } = string.Empty;
    }

    public sealed class ActionInfoItem : TabInfoItem
    {
        public string Text { get; set; } = string.Empty;
        public ICommand? Command { get; set; }
    }

    public sealed class PathInfoItem : TabInfoItem
    {
        public string Path { get; set; } = string.Empty;
    }
}
