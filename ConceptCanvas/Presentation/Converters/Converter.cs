using ConceptCanvas.Domain.Tabs.Models;
using System.Globalization;
using System.Windows.Data;

namespace ConceptCanvas.Presentation.Converters
{
    public class TabItemSelectedConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var selected = value as TabItemModel;
            var tab = parameter as TabItemModel;
            return ReferenceEquals(selected, tab);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // 单向绑定即可
            return Binding.DoNothing;
        }
    }

    public class DoubleToGridLengthConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double d && !double.IsNaN(d) && !double.IsInfinity(d))
            {
                return new System.Windows.GridLength(Math.Max(0, d), System.Windows.GridUnitType.Pixel);
            }

            return new System.Windows.GridLength(0, System.Windows.GridUnitType.Pixel);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}


