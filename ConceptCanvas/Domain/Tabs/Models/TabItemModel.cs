using ConceptCanvas.Domain.Pages.Models;
using System.ComponentModel;

namespace ConceptCanvas.Domain.Tabs.Models
{
    public class TabItemModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public Guid TabId { get; } = Guid.NewGuid();
        public Guid PageId { get; }
        public PageDefinition Definition { get; }
        public string TypeGlyph => Definition.IconGlyph;
        public string TypeGlyphFontFamily => Definition.IconFontFamily;

        private string _title;
        public string Title
        {
            get => _title;
            set
            {
                if (_title != value)
                {
                    _title = value;
                    OnPropertyChanged(nameof(Title));
                }
            }
        }

        private bool _isPinned;
        public bool IsPinned
        {
            get => _isPinned;
            set
            {
                if (_isPinned != value)
                {
                    _isPinned = value;
                    OnPropertyChanged(nameof(IsPinned));
                }
            }
        }

        public TabItemModel(PageDefinition definition, Guid pageId, string title)
        {
            Definition = definition;
            PageId = pageId;
            _title = title;
        }

        protected void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

