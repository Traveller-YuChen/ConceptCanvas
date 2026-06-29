using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.Presentation.Controls
{
    public class TabActionBar : ContentControl
    {
        static TabActionBar()
        {
            DefaultStyleKeyProperty.OverrideMetadata(
                typeof(TabActionBar),
                new FrameworkPropertyMetadata(typeof(TabActionBar)));
        }

        public TabStrip? TargetTabStrip
        {
            get => (TabStrip?)GetValue(TargetTabStripProperty);
            set => SetValue(TargetTabStripProperty, value);
        }

        public static readonly DependencyProperty TargetTabStripProperty =
            DependencyProperty.Register(
                nameof(TargetTabStrip),
                typeof(TabStrip),
                typeof(TabActionBar),
                new PropertyMetadata(null));

        public ICommand? AddTabCommand
        {
            get => (ICommand?)GetValue(AddTabCommandProperty);
            set => SetValue(AddTabCommandProperty, value);
        }

        public static readonly DependencyProperty AddTabCommandProperty =
            DependencyProperty.Register(
                nameof(AddTabCommand),
                typeof(ICommand),
                typeof(TabActionBar),
                new PropertyMetadata(null));
    }
}

