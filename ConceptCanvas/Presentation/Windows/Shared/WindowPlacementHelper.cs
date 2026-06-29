using System;
using System.Windows;

namespace ConceptCanvas.Presentation.Windows
{
    internal static class WindowPlacementHelper
    {
        internal static void CenterOwnedWindow(Window owner, Window child)
        {
            if (owner == null || child == null)
            {
                return;
            }

            var ownerWidth = owner.ActualWidth > 0 ? owner.ActualWidth : owner.Width;
            var ownerHeight = owner.ActualHeight > 0 ? owner.ActualHeight : owner.Height;
            var childWidth = child.Width;
            var childHeight = child.Height;

            if (double.IsNaN(childWidth) || childWidth <= 0)
            {
                childWidth = child.ActualWidth > 0 ? child.ActualWidth : child.MinWidth;
            }

            if (double.IsNaN(childHeight) || childHeight <= 0)
            {
                childHeight = child.ActualHeight > 0 ? child.ActualHeight : child.MinHeight;
            }

            var ownerScreenTopLeft = owner.PointToScreen(new System.Windows.Point(0, 0));
            var source = PresentationSource.FromVisual(owner);

            if (source?.CompositionTarget == null)
            {
                child.Left = owner.Left + Math.Max(0, (ownerWidth - childWidth) / 2d);
                child.Top = owner.Top + Math.Max(0, (ownerHeight - childHeight) / 2d);
                return;
            }

            var toDip = source.CompositionTarget.TransformFromDevice;
            var ownerDipTopLeft = toDip.Transform(ownerScreenTopLeft);

            child.Left = ownerDipTopLeft.X + Math.Max(0, (ownerWidth - childWidth) / 2d);
            child.Top = ownerDipTopLeft.Y + Math.Max(0, (ownerHeight - childHeight) / 2d);
        }
    }
}

