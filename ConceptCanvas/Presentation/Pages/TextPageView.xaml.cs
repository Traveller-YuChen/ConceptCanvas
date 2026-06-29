using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ConceptCanvas.Domain.Pages.Contracts;
using ConceptCanvas.Domain.Text;

namespace ConceptCanvas.Presentation.Pages
{
    public partial class TextPageView : UserControl
    {
        private const double MinZoom = 50;
        private const double MaxZoom = 300;

        private const double BasePageWidth = 920;
        private const double BasePageHeight = 1280;
        private const double PageGapWithFeatures = 28;
        private const double FlowPageHeightWithFeatures = BasePageHeight + PageGapWithFeatures;
        private const double PageHorizontalPadding = 72;
        private const double PageVerticalPadding = 64;
        private const double TextBottomMarginWithFeatures = PageVerticalPadding + PageGapWithFeatures;

        private const double WheelScrollStep = 48;
        private const double CtrlWheelZoomStep = 10;
        private const double TextAreaWidth = BasePageWidth - (PageHorizontalPadding * 2d);
        private const double PagedTextAreaHeight = BasePageHeight - (PageVerticalPadding * 2d);
        private const int FallbackLinesPerPage = 48;
        private const int RenderWindowOverscanPages = 3;

        private readonly DispatcherTimer _layoutDebounceTimer;

        private bool _scrollSyncUpdating;
        private bool _zoomSyncUpdating;
        private bool _contentSyncUpdating;
        private bool _pageLayoutUpdating;
        private bool _autoPageUpdatePending;
        private bool _syncingContinuousText;
        private bool _forceBringCaretIntoView;
        private bool _textMetricsDirty = true;
        private bool _hasVerticalCaretAnchorX;
        private double _verticalCaretAnchorX;

        private ZoomMode _zoomMode = ZoomMode.Percent;
        private INotifyPropertyChanged? _notifyDataContext;
        private readonly ObservableCollection<PageTextSlice> _pageSlices = new();
        private readonly List<PageTextSliceInfo> _logicalPageSlices = new();

        private string _editorText = string.Empty;
        private int _maxLinesPerPage = FallbackLinesPerPage;
        private int? _pendingCaretOffset;
        private int _backendPaginationPageCount = 1;
        private int _renderWindowStartPageIndex = -1;
        private int _renderWindowEndPageIndex = -1;

        private enum ZoomMode
        {
            Percent,
            FitPageWidth,
            FitTextWidth,
            FitWholePage
        }

        public TextPageView()
        {
            InitializeComponent();
            PagedEditorPages.ItemsSource = _pageSlices;

            _layoutDebounceTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(45)
            };
            _layoutDebounceTimer.Tick += LayoutDebounceTimer_OnTick;

            Loaded += OnLoaded;
            SizeChanged += OnViewSizeChanged;
            DataContextChanged += OnDataContextChanged;
            ZoomMenu.Closed += (_, _) => ZoomMenuButton.IsChecked = false;
        }

        public bool HandleCtrlWheelZoom(int delta)
        {
            if (delta == 0)
            {
                return false;
            }

            var current = ZoomSlider.Value;
            var target = delta > 0
                ? Math.Ceiling((current + CtrlWheelZoomStep * 0.1) / CtrlWheelZoomStep) * CtrlWheelZoomStep
                : Math.Floor((current - CtrlWheelZoomStep * 0.1) / CtrlWheelZoomStep) * CtrlWheelZoomStep;

            if (delta > 0 && target <= current)
            {
                target = current + CtrlWheelZoomStep;
            }
            else if (delta < 0 && target >= current)
            {
                target = current - CtrlWheelZoomStep;
            }

            ApplyZoom(target, ZoomMode.Percent, updateSlider: true);
            return true;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyDisplayMode();
            PullContentFromDataContext();
            ApplyZoom(100, ZoomMode.Percent, updateSlider: true);
            RequestAutoPageLayoutUpdate(immediate: true);
            UpdateExternalScrollBars();
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_notifyDataContext != null)
            {
                _notifyDataContext.PropertyChanged -= DataContextOnPropertyChanged;
                _notifyDataContext = null;
            }

            if (DataContext is INotifyPropertyChanged notify)
            {
                _notifyDataContext = notify;
                _notifyDataContext.PropertyChanged += DataContextOnPropertyChanged;
            }

            ApplyDisplayMode();
            PullContentFromDataContext();
            RequestAutoPageLayoutUpdate(immediate: true);
        }

        private void DataContextOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.PropertyName) ||
                string.Equals(e.PropertyName, nameof(ITextPageContent.Content), StringComparison.Ordinal))
            {
                PullContentFromDataContext();
            }

            if (string.IsNullOrWhiteSpace(e.PropertyName) ||
                string.Equals(e.PropertyName, nameof(ITextPagePaginationSettings.IsPaginationEnabled), StringComparison.Ordinal))
            {
                CaptureCurrentCaretOffset();
                _forceBringCaretIntoView = true;
                ApplyDisplayMode();
                RequestAutoPageLayoutUpdate(immediate: true);
            }
        }

        private void PullContentFromDataContext()
        {
            var content = ReadContentFromDataContext();
            if (content == null)
            {
                return;
            }

            var editorText = ToEditorText(content);
            if (string.Equals(_editorText, editorText, StringComparison.Ordinal))
            {
                RequestAutoPageLayoutUpdate();
                return;
            }

            _contentSyncUpdating = true;
            try
            {
                _editorText = editorText;
                _pendingCaretOffset = null;
                SyncContinuousEditorText();
            }
            finally
            {
                _contentSyncUpdating = false;
            }

            RequestAutoPageLayoutUpdate(immediate: true);
        }

        private void PushContentToDataContext()
        {
            if (DataContext is not ITextPageContent textContent)
            {
                return;
            }

            var normalized = TextNormalization.NormalizeLineEndings(_editorText);
            if (!string.Equals(textContent.Content, normalized, StringComparison.Ordinal))
            {
                textContent.Content = normalized;
            }
        }

        private string? ReadContentFromDataContext()
        {
            if (DataContext is not ITextPageContent textContent)
            {
                return null;
            }

            return textContent.Content ?? string.Empty;
        }

        private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
        {
            ReapplyFitModeIfNeeded();
        }

        private void EditorScrollViewer_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            ReapplyFitModeIfNeeded();
            UpdateExternalScrollBars();
        }

        private void EditorScrollViewer_OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (ShowPageFeatures() && _logicalPageSlices.Count > 0)
            {
                UpdateRenderedPageWindow(force: false);
            }

            UpdateExternalScrollBars();
        }

        private void ExternalVerticalScrollBar_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_scrollSyncUpdating)
            {
                return;
            }

            ScrollToOffsets(EditorScrollViewer.HorizontalOffset, e.NewValue);
        }

        private void ExternalHorizontalScrollBar_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_scrollSyncUpdating)
            {
                return;
            }

            ScrollToOffsets(e.NewValue, EditorScrollViewer.VerticalOffset);
        }

        private void EditorTextBox_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                return;
            }

            var maxVertical = Math.Max(EditorScrollViewer.ScrollableHeight, 0);
            if (maxVertical <= 0)
            {
                return;
            }

            var wheelTicks = e.Delta / Mouse.MouseWheelDeltaForOneLine;
            var targetVertical = EditorScrollViewer.VerticalOffset - (wheelTicks * WheelScrollStep);
            ScrollToOffsets(EditorScrollViewer.HorizontalOffset, targetVertical);
            e.Handled = true;
        }

        private void EditorTextBox_OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _hasVerticalCaretAnchorX = false;
        }

        private void PagedTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_contentSyncUpdating)
            {
                return;
            }

            if (sender is not TextBox textBox || textBox.Tag is not PageTextSlice slice)
            {
                return;
            }

            var visibleText = textBox.Text ?? string.Empty;
            if (string.Equals(visibleText, slice.Text, StringComparison.Ordinal))
            {
                return;
            }

            var replacement = visibleText + slice.HiddenSuffix;
            _hasVerticalCaretAnchorX = false;
            ReplaceEditorRange(
                slice.Start,
                slice.FullLength,
                replacement,
                slice.Start + Math.Min(textBox.CaretIndex, visibleText.Length));
        }

        private void ContinuousEditorTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_contentSyncUpdating || _syncingContinuousText)
            {
                return;
            }

            var nextText = ContinuousEditorTextBox.Text ?? string.Empty;
            if (string.Equals(_editorText, nextText, StringComparison.Ordinal))
            {
                return;
            }

            _hasVerticalCaretAnchorX = false;
            ApplyEditorText(nextText, Math.Min(ContinuousEditorTextBox.CaretIndex, nextText.Length));
        }

        private void PagedTextBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox textBox || textBox.Tag is not PageTextSlice slice)
            {
                return;
            }

            if (e.Key == Key.Up || e.Key == Key.Down)
            {
                e.Handled = HandlePagedVerticalMove(textBox, slice, moveUp: e.Key == Key.Up);
                return;
            }

            _hasVerticalCaretAnchorX = false;

            if (textBox.SelectionLength != 0)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.Back when textBox.CaretIndex == 0 && slice.Start > 0:
                {
                    var deleteLength = GetDeleteLengthBackward(_editorText, slice.Start);
                    var deleteStart = slice.Start - deleteLength;
                    ReplaceEditorRange(deleteStart, deleteLength, string.Empty, deleteStart);
                    e.Handled = true;
                    break;
                }

                case Key.Delete when textBox.CaretIndex == textBox.Text.Length:
                {
                    if (!string.IsNullOrEmpty(slice.HiddenSuffix))
                    {
                        ReplaceEditorRange(
                            slice.Start + slice.VisibleLength,
                            slice.HiddenSuffix.Length,
                            string.Empty,
                            slice.Start + slice.VisibleLength);
                        e.Handled = true;
                    }
                    else if (slice.Start + slice.FullLength < _editorText.Length)
                    {
                        var deleteStart = slice.Start + slice.FullLength;
                        var deleteLength = GetDeleteLengthForward(_editorText, deleteStart);
                        ReplaceEditorRange(deleteStart, deleteLength, string.Empty, slice.Start + slice.VisibleLength);
                        e.Handled = true;
                    }

                    break;
                }

                case Key.Left when textBox.CaretIndex == 0:
                    e.Handled = MoveFocusToAdjacentPage(slice, -1, toEnd: true);
                    break;

                case Key.Right when textBox.CaretIndex == textBox.Text.Length:
                    e.Handled = MoveFocusToAdjacentPage(slice, 1, toEnd: false);
                    break;

            }
        }

        private void ZoomMenuButton_Click(object sender, RoutedEventArgs e)
        {
            ZoomMenu.IsOpen = !ZoomMenu.IsOpen;
            ZoomMenuButton.IsChecked = ZoomMenu.IsOpen;
            ScaleDisplay.Text = ZoomMenu.IsOpen ? "\u25B4" : "\u25BE";
        }

        private void ZoomPresetMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem menu || menu.Tag is not string value)
            {
                return;
            }

            if (double.TryParse(value, out var percent))
            {
                ApplyZoom(percent, ZoomMode.Percent, updateSlider: true);
            }
        }

        private void ZoomFitMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem menu || menu.Tag is not string modeTag)
            {
                return;
            }

            switch (modeTag)
            {
                case "PageWidth":
                    ApplyZoom(ComputeFitPageWidthPercent(), ZoomMode.FitPageWidth, updateSlider: true);
                    break;
                case "TextWidth":
                    ApplyZoom(ComputeFitTextWidthPercent(), ZoomMode.FitTextWidth, updateSlider: true);
                    break;
                case "WholePage":
                    ApplyZoom(ComputeFitWholePagePercent(), ZoomMode.FitWholePage, updateSlider: true);
                    break;
            }
        }

        private void ZoomInButton_Click(object sender, RoutedEventArgs e)
        {
            var current = ZoomSlider.Value;
            var next = Math.Ceiling((current + 0.1) / 10d) * 10d;
            if (next <= current)
            {
                next = current + 10d;
            }

            ApplyZoom(next, ZoomMode.Percent, updateSlider: true);
        }

        private void ZoomOutButton_Click(object sender, RoutedEventArgs e)
        {
            var current = ZoomSlider.Value;
            var next = Math.Floor((current - 0.1) / 10d) * 10d;
            if (next >= current)
            {
                next = current - 10d;
            }

            ApplyZoom(next, ZoomMode.Percent, updateSlider: true);
        }

        private void ZoomSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_zoomSyncUpdating)
            {
                return;
            }

            ApplyZoom(e.NewValue, ZoomMode.Percent, updateSlider: false);
        }

        private void ApplyZoom(double percent, ZoomMode mode, bool updateSlider)
        {
            var clamped = Math.Clamp(percent, MinZoom, MaxZoom);
            var nextScale = clamped / 100d;

            var currentScale = DocumentScale.ScaleX;
            if (currentScale <= 0)
            {
                currentScale = 1;
            }

            var viewportWidth = Math.Max(EditorScrollViewer.ViewportWidth, 0);
            var viewportHeight = Math.Max(EditorScrollViewer.ViewportHeight, 0);
            var centerLogicalX = (EditorScrollViewer.HorizontalOffset + (viewportWidth / 2d)) / currentScale;
            var centerLogicalY = (EditorScrollViewer.VerticalOffset + (viewportHeight / 2d)) / currentScale;

            DocumentScale.ScaleX = nextScale;
            DocumentScale.ScaleY = nextScale;

            _zoomMode = mode;
            ZoomTextBlock.Text = $"{Math.Round(clamped):0}%";

            if (updateSlider)
            {
                _zoomSyncUpdating = true;
                try
                {
                    ZoomSlider.Value = clamped;
                }
                finally
                {
                    _zoomSyncUpdating = false;
                }
            }

            EditorScrollViewer.UpdateLayout();

            var targetHorizontal = centerLogicalX * nextScale - (EditorScrollViewer.ViewportWidth / 2d);
            var targetVertical = centerLogicalY * nextScale - (EditorScrollViewer.ViewportHeight / 2d);
            ScrollToOffsets(targetHorizontal, targetVertical);
        }

        private void ReapplyFitModeIfNeeded()
        {
            switch (_zoomMode)
            {
                case ZoomMode.FitPageWidth:
                    ApplyZoom(ComputeFitPageWidthPercent(), ZoomMode.FitPageWidth, updateSlider: true);
                    break;
                case ZoomMode.FitTextWidth:
                    ApplyZoom(ComputeFitTextWidthPercent(), ZoomMode.FitTextWidth, updateSlider: true);
                    break;
                case ZoomMode.FitWholePage:
                    ApplyZoom(ComputeFitWholePagePercent(), ZoomMode.FitWholePage, updateSlider: true);
                    break;
            }
        }

        private double ComputeFitPageWidthPercent()
        {
            var viewportWidth = Math.Max(0, EditorScrollViewer.ViewportWidth - 56);
            if (viewportWidth <= 0 || BasePageWidth <= 0)
            {
                return 100;
            }

            return viewportWidth / BasePageWidth * 100d;
        }

        private double ComputeFitTextWidthPercent()
        {
            var viewportWidth = Math.Max(0, EditorScrollViewer.ViewportWidth - 56);
            if (viewportWidth <= 0 || TextAreaWidth <= 0)
            {
                return 100;
            }

            return viewportWidth / TextAreaWidth * 100d;
        }

        private double ComputeFitWholePagePercent()
        {
            var viewportWidth = Math.Max(0, EditorScrollViewer.ViewportWidth - 56);
            var viewportHeight = Math.Max(0, EditorScrollViewer.ViewportHeight - 56);
            if (viewportWidth <= 0 || viewportHeight <= 0 || BasePageWidth <= 0)
            {
                return 100;
            }

            var targetHeight = ShowPageFeatures()
                ? FlowPageHeightWithFeatures
                : Math.Max(ContinuousEditorSurface.Height, BasePageHeight);

            var fitByWidth = viewportWidth / BasePageWidth * 100d;
            var fitByHeight = viewportHeight / Math.Max(1, targetHeight) * 100d;
            return Math.Min(fitByWidth, fitByHeight);
        }

        private void ScrollToOffsets(double horizontal, double vertical)
        {
            _scrollSyncUpdating = true;
            try
            {
                var clampedHorizontal = ClampToRange(horizontal, 0, Math.Max(EditorScrollViewer.ScrollableWidth, 0));
                var clampedVertical = ClampToRange(vertical, 0, Math.Max(EditorScrollViewer.ScrollableHeight, 0));
                EditorScrollViewer.ScrollToHorizontalOffset(clampedHorizontal);
                EditorScrollViewer.ScrollToVerticalOffset(clampedVertical);
            }
            finally
            {
                _scrollSyncUpdating = false;
            }

            UpdateExternalScrollBars();
        }

        private void UpdateExternalScrollBars()
        {
            if (_scrollSyncUpdating)
            {
                return;
            }

            _scrollSyncUpdating = true;
            try
            {
                var maxVertical = Math.Max(EditorScrollViewer.ScrollableHeight, 0);
                var maxHorizontal = Math.Max(EditorScrollViewer.ScrollableWidth, 0);

                ExternalVerticalScrollBar.Visibility = maxVertical > 0.5 ? Visibility.Visible : Visibility.Collapsed;
                ExternalHorizontalScrollBar.Visibility = maxHorizontal > 0.5 ? Visibility.Visible : Visibility.Collapsed;

                ExternalVerticalScrollBar.Minimum = 0;
                ExternalVerticalScrollBar.Maximum = maxVertical;
                ExternalVerticalScrollBar.ViewportSize = Math.Max(EditorScrollViewer.ViewportHeight, 0);
                ExternalVerticalScrollBar.LargeChange = EditorScrollViewer.ViewportHeight > 0 ? EditorScrollViewer.ViewportHeight : 120;
                ExternalVerticalScrollBar.SmallChange = 18;
                ExternalVerticalScrollBar.Value = ClampToRange(EditorScrollViewer.VerticalOffset, 0, maxVertical);

                ExternalHorizontalScrollBar.Minimum = 0;
                ExternalHorizontalScrollBar.Maximum = maxHorizontal;
                ExternalHorizontalScrollBar.ViewportSize = Math.Max(EditorScrollViewer.ViewportWidth, 0);
                ExternalHorizontalScrollBar.LargeChange = EditorScrollViewer.ViewportWidth > 0 ? EditorScrollViewer.ViewportWidth : 120;
                ExternalHorizontalScrollBar.SmallChange = 18;
                ExternalHorizontalScrollBar.Value = ClampToRange(EditorScrollViewer.HorizontalOffset, 0, maxHorizontal);
            }
            finally
            {
                _scrollSyncUpdating = false;
            }
        }

        private void RequestAutoPageLayoutUpdate(bool immediate = false)
        {
            if (immediate)
            {
                _layoutDebounceTimer.Stop();
                _autoPageUpdatePending = false;
                UpdateEditorLayout();
                UpdateExternalScrollBars();
                return;
            }

            _autoPageUpdatePending = true;
            _layoutDebounceTimer.Stop();
            _layoutDebounceTimer.Start();
        }

        private void LayoutDebounceTimer_OnTick(object? sender, EventArgs e)
        {
            _layoutDebounceTimer.Stop();
            if (!_autoPageUpdatePending)
            {
                return;
            }

            _autoPageUpdatePending = false;
            UpdateEditorLayout();
            UpdateExternalScrollBars();
        }

        private void UpdateEditorLayout()
        {
            if (_pageLayoutUpdating)
            {
                return;
            }

            _pageLayoutUpdating = true;
            try
            {
                EnsureTextMetrics();
                ApplyDisplayMode();

                var measurement = MeasureEditorText(_editorText);
                _backendPaginationPageCount = Math.Max(1, (int)Math.Ceiling(measurement.LineCount / (double)Math.Max(1, _maxLinesPerPage)));

                if (ShowPageFeatures())
                {
                    UpdatePagedSurfaceLayout(measurement.LineCount);
                    RestorePendingCaretIfNeeded(pagedMode: true);
                }
                else
                {
                    UpdateContinuousSurfaceLayout(measurement.ExtentHeight);
                    RestorePendingCaretIfNeeded(pagedMode: false);
                }
            }
            finally
            {
                _forceBringCaretIntoView = false;
                _pageLayoutUpdating = false;
            }
        }

        private void ApplyDisplayMode()
        {
            var showPageFeatures = ShowPageFeatures();
            PagedEditorPages.Visibility = showPageFeatures ? Visibility.Visible : Visibility.Collapsed;
            ContinuousEditorSurface.Visibility = showPageFeatures ? Visibility.Collapsed : Visibility.Visible;
        }

        private bool ShowPageFeatures()
        {
            if (DataContext is ITextPagePaginationSettings settings)
            {
                return settings.IsPaginationEnabled;
            }

            return true;
        }

        private void EnsureTextMetrics()
        {
            if (!_textMetricsDirty)
            {
                return;
            }

            var measurement = MeasureEditorText("A\r\nA");
            if (measurement.LineCount <= 0)
            {
                _maxLinesPerPage = FallbackLinesPerPage;
                _textMetricsDirty = false;
                return;
            }

            var lineHeight = measurement.ExtentHeight / measurement.LineCount;
            if (lineHeight <= 0 || double.IsNaN(lineHeight) || double.IsInfinity(lineHeight))
            {
                lineHeight = 24d;
            }

            _maxLinesPerPage = Math.Max(1, (int)Math.Floor(PagedTextAreaHeight / lineHeight));
            _textMetricsDirty = false;
        }

        private void UpdatePagedSurfaceLayout(int measuredLineCount)
        {
            var nextLogicalSlices = BuildPageSlices(_editorText, measuredLineCount);
            _logicalPageSlices.Clear();
            _logicalPageSlices.AddRange(nextLogicalSlices);
            _backendPaginationPageCount = Math.Max(1, _logicalPageSlices.Count);
            _renderWindowStartPageIndex = -1;
            _renderWindowEndPageIndex = -1;
            UpdateRenderedPageWindow(force: true);

            var requiredHeight = Math.Max(1, _backendPaginationPageCount) * FlowPageHeightWithFeatures;
            if (!AreClose(DocumentPage.Height, requiredHeight))
            {
                DocumentPage.Height = requiredHeight;
            }
        }

        private void UpdateRenderedPageWindow(bool force, int? preferredPageIndex = null)
        {
            if (_logicalPageSlices.Count == 0)
            {
                _pageSlices.Clear();
                return;
            }

            ComputeRenderWindowRange(
                totalPages: _logicalPageSlices.Count,
                preferredPageIndex: preferredPageIndex,
                out var windowStart,
                out var windowEnd);

            if (!force &&
                windowStart == _renderWindowStartPageIndex &&
                windowEnd == _renderWindowEndPageIndex)
            {
                return;
            }

            _renderWindowStartPageIndex = windowStart;
            _renderWindowEndPageIndex = windowEnd;

            var windowSlices = new List<PageTextSliceInfo>(windowEnd - windowStart + 1);
            for (var pageIndex = windowStart; pageIndex <= windowEnd; pageIndex++)
            {
                windowSlices.Add(_logicalPageSlices[pageIndex]);
            }

            SyncPageSlices(windowSlices);
        }

        private void ComputeRenderWindowRange(int totalPages, int? preferredPageIndex, out int startPage, out int endPage)
        {
            if (totalPages <= 0)
            {
                startPage = 0;
                endPage = -1;
                return;
            }

            if (preferredPageIndex.HasValue)
            {
                var center = Math.Clamp(preferredPageIndex.Value, 0, totalPages - 1);
                startPage = Math.Max(0, center - RenderWindowOverscanPages);
                endPage = Math.Min(totalPages - 1, center + RenderWindowOverscanPages);
                return;
            }

            var scale = DocumentScale.ScaleY;
            if (scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale))
            {
                scale = 1d;
            }

            var logicalOffset = Math.Max(0, EditorScrollViewer.VerticalOffset / scale);
            var logicalViewport = Math.Max(FlowPageHeightWithFeatures, EditorScrollViewer.ViewportHeight / scale);

            var visibleStartPage = Math.Clamp((int)Math.Floor(logicalOffset / FlowPageHeightWithFeatures), 0, totalPages - 1);
            var visibleEndPage = Math.Clamp(
                (int)Math.Floor((logicalOffset + logicalViewport) / FlowPageHeightWithFeatures),
                visibleStartPage,
                totalPages - 1);

            startPage = Math.Max(0, visibleStartPage - RenderWindowOverscanPages);
            endPage = Math.Min(totalPages - 1, visibleEndPage + RenderWindowOverscanPages);
        }

        private void UpdateContinuousSurfaceLayout(double measuredExtentHeight)
        {
            SyncContinuousEditorText();

            var textHeight = Math.Max(PagedTextAreaHeight, measuredExtentHeight);
            var surfaceHeight = Math.Max(BasePageHeight, textHeight + (PageVerticalPadding * 2d));

            if (!AreClose(ContinuousEditorTextBox.Height, textHeight))
            {
                ContinuousEditorTextBox.Height = textHeight;
            }

            if (!AreClose(ContinuousEditorSurface.Height, surfaceHeight))
            {
                ContinuousEditorSurface.Height = surfaceHeight;
            }

            if (!AreClose(DocumentPage.Height, surfaceHeight))
            {
                DocumentPage.Height = surfaceHeight;
            }
        }

        private void SyncContinuousEditorText()
        {
            if (string.Equals(ContinuousEditorTextBox.Text, _editorText, StringComparison.Ordinal))
            {
                return;
            }

            _syncingContinuousText = true;
            try
            {
                ContinuousEditorTextBox.Text = _editorText;
            }
            finally
            {
                _syncingContinuousText = false;
            }
        }

        private void SyncPageSlices(IReadOnlyList<PageTextSliceInfo> nextSlices)
        {
            var activeTextBox = Keyboard.FocusedElement as TextBox;
            var activeSlice = activeTextBox?.Tag as PageTextSlice;
            var activeVisibleText = activeTextBox?.Text;

            while (_pageSlices.Count > nextSlices.Count)
            {
                _pageSlices.RemoveAt(_pageSlices.Count - 1);
            }

            for (var index = 0; index < nextSlices.Count; index++)
            {
                if (index >= _pageSlices.Count)
                {
                    _pageSlices.Add(new PageTextSlice(nextSlices[index]));
                    continue;
                }

                var suppressTextUpdate =
                    ReferenceEquals(activeSlice, _pageSlices[index]) &&
                    string.Equals(activeVisibleText, nextSlices[index].Text, StringComparison.Ordinal);

                _pageSlices[index].UpdateFrom(nextSlices[index], suppressTextUpdate);
            }

            if (_pageSlices.Count == 0)
            {
                _pageSlices.Add(new PageTextSlice(new PageTextSliceInfo(
                    pageNumber: 1,
                    start: 0,
                    fullLength: 0,
                    text: string.Empty,
                    hiddenSuffix: string.Empty,
                    showPageFeatures: true,
                    containerHeight: FlowPageHeightWithFeatures,
                    editorMargin: new Thickness(PageHorizontalPadding, PageVerticalPadding, PageHorizontalPadding, TextBottomMarginWithFeatures),
                    topOffset: 0d)));
            }
        }

        private List<PageTextSliceInfo> BuildPageSlices(string editorText, int measuredLineCount)
        {
            var lineCount = Math.Max(1, measuredLineCount);
            var linesPerPage = Math.Max(1, _maxLinesPerPage);
            var slices = new List<PageTextSliceInfo>(Math.Max(1, (int)Math.Ceiling(lineCount / (double)linesPerPage)));
            var editorMargin = new Thickness(PageHorizontalPadding, PageVerticalPadding, PageHorizontalPadding, TextBottomMarginWithFeatures);

            for (var startLine = 0; startLine < lineCount; startLine += linesPerPage)
            {
                var start = LayoutMeasureTextBox.GetCharacterIndexFromLineIndex(startLine);
                if (start < 0)
                {
                    start = 0;
                }

                var nextLine = startLine + linesPerPage;
                var isLastSlice = nextLine >= lineCount;
                var end = isLastSlice
                    ? editorText.Length
                    : LayoutMeasureTextBox.GetCharacterIndexFromLineIndex(nextLine);

                if (end < 0)
                {
                    end = editorText.Length;
                }

                end = Math.Clamp(end, start, editorText.Length);

                var fullText = editorText.Substring(start, end - start);
                var hiddenSuffix = string.Empty;
                var visibleText = fullText;
                if (!isLastSlice && fullText.EndsWith("\r\n", StringComparison.Ordinal))
                {
                    visibleText = fullText[..^2];
                    hiddenSuffix = "\r\n";
                }

                slices.Add(new PageTextSliceInfo(
                    pageNumber: slices.Count + 1,
                    start: start,
                    fullLength: end - start,
                    text: visibleText,
                    hiddenSuffix: hiddenSuffix,
                    showPageFeatures: true,
                    containerHeight: FlowPageHeightWithFeatures,
                    editorMargin: editorMargin,
                    topOffset: slices.Count * FlowPageHeightWithFeatures));
            }

            if (slices.Count == 0)
            {
                slices.Add(new PageTextSliceInfo(
                    pageNumber: 1,
                    start: 0,
                    fullLength: editorText.Length,
                    text: editorText,
                    hiddenSuffix: string.Empty,
                    showPageFeatures: true,
                    containerHeight: FlowPageHeightWithFeatures,
                    editorMargin: editorMargin,
                    topOffset: 0d));
            }

            return slices;
        }

        private TextMeasurement MeasureEditorText(string editorText)
        {
            var text = string.IsNullOrEmpty(editorText) ? " " : editorText;
            if (!string.Equals(LayoutMeasureTextBox.Text, text, StringComparison.Ordinal))
            {
                LayoutMeasureTextBox.Text = text;
            }

            LayoutMeasureTextBox.Width = TextAreaWidth;
            LayoutMeasureTextBox.ApplyTemplate();
            LayoutMeasureTextBox.Measure(new System.Windows.Size(TextAreaWidth, double.PositiveInfinity));
            LayoutMeasureTextBox.Arrange(new Rect(0, 0, TextAreaWidth, Math.Max(BasePageHeight * 16d, 24000d)));
            LayoutMeasureTextBox.UpdateLayout();

            var lineCount = LayoutMeasureTextBox.LineCount;
            if (lineCount <= 0)
            {
                lineCount = CountLogicalLines(text);
            }

            var extentHeight = LayoutMeasureTextBox.ExtentHeight;
            if (extentHeight <= 0 || double.IsNaN(extentHeight) || double.IsInfinity(extentHeight))
            {
                extentHeight = Math.Max(1, lineCount) * 24d;
            }

            return new TextMeasurement(lineCount, extentHeight);
        }

        private void ReplaceEditorRange(int start, int deleteLength, string insertedText, int? caretOffset = null)
        {
            var safeStart = Math.Clamp(start, 0, _editorText.Length);
            var safeDeleteLength = Math.Clamp(deleteLength, 0, _editorText.Length - safeStart);

            var nextText =
                _editorText.Substring(0, safeStart) +
                (insertedText ?? string.Empty) +
                _editorText.Substring(safeStart + safeDeleteLength);

            ApplyEditorText(nextText, caretOffset);
        }

        private void ApplyEditorText(string nextText, int? caretOffset)
        {
            nextText ??= string.Empty;
            _editorText = nextText;
            _pendingCaretOffset = caretOffset.HasValue
                ? Math.Clamp(caretOffset.Value, 0, _editorText.Length)
                : null;

            SyncContinuousEditorText();
            PushContentToDataContext();
            RequestAutoPageLayoutUpdate();
        }

        private void CaptureCurrentCaretOffset()
        {
            if (Keyboard.FocusedElement is TextBox textBox)
            {
                if (textBox.Tag is PageTextSlice slice)
                {
                    _pendingCaretOffset = slice.Start + Math.Min(textBox.CaretIndex, slice.VisibleLength);
                    return;
                }

                if (ReferenceEquals(textBox, ContinuousEditorTextBox))
                {
                    _pendingCaretOffset = Math.Min(textBox.CaretIndex, _editorText.Length);
                }
            }
        }

        private void RestorePendingCaretIfNeeded(bool pagedMode)
        {
            if (!_pendingCaretOffset.HasValue)
            {
                return;
            }

            var targetOffset = Math.Clamp(_pendingCaretOffset.Value, 0, _editorText.Length);
            var restored = pagedMode
                ? RestoreCaretInPagedEditor(targetOffset)
                : RestoreCaretInContinuousEditor(targetOffset);

            if (restored)
            {
                _pendingCaretOffset = null;
            }
        }

        private bool RestoreCaretInContinuousEditor(int targetOffset)
        {
            var safeOffset = Math.Clamp(targetOffset, 0, ContinuousEditorTextBox.Text.Length);
            if (ContinuousEditorTextBox.IsKeyboardFocused)
            {
                if (ContinuousEditorTextBox.CaretIndex != safeOffset)
                {
                    ContinuousEditorTextBox.CaretIndex = safeOffset;
                }
                ContinuousEditorTextBox.SelectionLength = 0;
                if (_forceBringCaretIntoView)
                {
                    ContinuousEditorTextBox.ScrollToLine(ContinuousEditorTextBox.GetLineIndexFromCharacterIndex(safeOffset));
                    ContinuousEditorTextBox.BringIntoView();
                }
                return true;
            }

            if (_forceBringCaretIntoView)
            {
                ContinuousEditorTextBox.Focus();
                ContinuousEditorTextBox.CaretIndex = safeOffset;
                ContinuousEditorTextBox.SelectionLength = 0;
                ContinuousEditorTextBox.ScrollToLine(ContinuousEditorTextBox.GetLineIndexFromCharacterIndex(safeOffset));
                ContinuousEditorTextBox.BringIntoView();
                return true;
            }

            return false;
        }

        private bool RestoreCaretInPagedEditor(int targetOffset)
        {
            if (!TryResolvePageByOffset(targetOffset, out var targetPageIndex, out var targetLocalOffset))
            {
                return false;
            }

            if (!EnsurePageRendered(targetPageIndex))
            {
                return false;
            }

            var targetSlice = FindRenderedSliceByPageNumber(targetPageIndex + 1);
            if (targetSlice == null)
            {
                return false;
            }

            var textBox = TryFindPageTextBox(targetSlice);
            if (textBox == null)
            {
                return false;
            }

            var focusedSlice = (Keyboard.FocusedElement as TextBox)?.Tag as PageTextSlice;
            var pageChanged = !ReferenceEquals(focusedSlice, targetSlice);

            if (textBox.IsKeyboardFocused)
            {
                if (textBox.CaretIndex != targetLocalOffset)
                {
                    textBox.CaretIndex = targetLocalOffset;
                }
                textBox.SelectionLength = 0;
                if (_forceBringCaretIntoView)
                {
                    textBox.BringIntoView();
                }
                return true;
            }

            if (pageChanged || _forceBringCaretIntoView)
            {
                textBox.Focus();
                textBox.CaretIndex = targetLocalOffset;
                textBox.SelectionLength = 0;
                if (_forceBringCaretIntoView)
                {
                    textBox.BringIntoView();
                }
                return true;
            }

            return false;
        }

        private TextBox? TryFindPageTextBox(PageTextSlice slice)
        {
            PagedEditorPages.UpdateLayout();
            if (PagedEditorPages.ItemContainerGenerator.ContainerFromItem(slice) is not DependencyObject container)
            {
                return null;
            }

            return FindVisualChild<TextBox>(container);
        }

        private bool TryResolvePageByOffset(int targetOffset, out int pageIndex, out int localOffset)
        {
            pageIndex = -1;
            localOffset = 0;
            if (_logicalPageSlices.Count == 0)
            {
                return false;
            }

            var resolvedPage = _logicalPageSlices.Count - 1;
            var resolvedLocalOffset = _logicalPageSlices[resolvedPage].Text.Length;
            for (var index = 0; index < _logicalPageSlices.Count; index++)
            {
                var slice = _logicalPageSlices[index];
                var visibleEnd = slice.Start + slice.Text.Length;
                if (targetOffset <= visibleEnd)
                {
                    resolvedPage = index;
                    resolvedLocalOffset = Math.Clamp(targetOffset - slice.Start, 0, slice.Text.Length);
                    break;
                }
            }

            pageIndex = resolvedPage;
            localOffset = resolvedLocalOffset;
            return true;
        }

        private bool EnsurePageRendered(int targetPageIndex)
        {
            if (targetPageIndex < 0 || targetPageIndex >= _logicalPageSlices.Count)
            {
                return false;
            }

            if (_renderWindowStartPageIndex <= targetPageIndex &&
                targetPageIndex <= _renderWindowEndPageIndex)
            {
                return true;
            }

            UpdateRenderedPageWindow(force: true, preferredPageIndex: targetPageIndex);
            return true;
        }

        private PageTextSlice? FindRenderedSliceByPageNumber(int pageNumber)
        {
            foreach (var slice in _pageSlices)
            {
                if (slice.PageNumber == pageNumber)
                {
                    return slice;
                }
            }

            return null;
        }

        private bool MoveFocusToAdjacentPage(PageTextSlice currentSlice, int offset, bool toEnd)
        {
            var currentPageIndex = currentSlice.PageNumber - 1;
            var targetPageIndex = currentPageIndex + offset;
            if (targetPageIndex < 0 || targetPageIndex >= _logicalPageSlices.Count)
            {
                return false;
            }

            var targetSlice = _logicalPageSlices[targetPageIndex];
            _pendingCaretOffset = toEnd
                ? targetSlice.Start + targetSlice.Text.Length
                : targetSlice.Start;

            _forceBringCaretIntoView = true;
            return RestoreCaretInPagedEditor(_pendingCaretOffset.Value);
        }

        private bool HandlePagedVerticalMove(TextBox currentTextBox, PageTextSlice currentSlice, bool moveUp)
        {
            var lineCount = GetLineCountSafe(currentTextBox);
            var lineIndex = currentTextBox.GetLineIndexFromCharacterIndex(currentTextBox.CaretIndex);
            if (lineIndex < 0)
            {
                return false;
            }

            if (!_hasVerticalCaretAnchorX)
            {
                var caretRect = currentTextBox.GetRectFromCharacterIndex(currentTextBox.CaretIndex, true);
                _verticalCaretAnchorX = double.IsNaN(caretRect.X) || double.IsInfinity(caretRect.X)
                    ? 0d
                    : caretRect.X + 1d;
                _hasVerticalCaretAnchorX = true;
            }

            var targetLineInCurrentPage = moveUp ? lineIndex - 1 : lineIndex + 1;
            if (0 <= targetLineInCurrentPage && targetLineInCurrentPage < lineCount)
            {
                var targetLocalOffset = ResolveCaretByAnchor(currentTextBox, currentSlice, targetLineInCurrentPage, moveUp);
                if (targetLocalOffset < 0)
                {
                    return false;
                }

                currentTextBox.CaretIndex = targetLocalOffset;
                currentTextBox.SelectionLength = 0;
                return true;
            }

            var currentPageIndex = currentSlice.PageNumber - 1;
            var targetPageIndex = currentPageIndex + (moveUp ? -1 : 1);
            if (targetPageIndex < 0 || targetPageIndex >= _logicalPageSlices.Count)
            {
                return false;
            }

            if (!EnsurePageRendered(targetPageIndex))
            {
                return false;
            }

            var targetSlice = FindRenderedSliceByPageNumber(targetPageIndex + 1);
            if (targetSlice == null)
            {
                return false;
            }

            var targetTextBox = TryFindPageTextBox(targetSlice);
            if (targetTextBox == null)
            {
                return false;
            }

            var targetLine = moveUp
                ? Math.Max(0, GetLineCountSafe(targetTextBox) - 1)
                : 0;

            var targetLocal = ResolveCaretByAnchor(targetTextBox, targetSlice, targetLine, moveUp);
            if (targetLocal < 0)
            {
                targetLocal = moveUp ? targetSlice.Text.Length : 0;
            }

            _pendingCaretOffset = _logicalPageSlices[targetPageIndex].Start + targetLocal;
            _forceBringCaretIntoView = true;
            return RestoreCaretInPagedEditor(_pendingCaretOffset.Value);
        }

        private int GetLineCountSafe(TextBox textBox)
        {
            var lineCount = textBox.LineCount;
            if (lineCount > 0)
            {
                return lineCount;
            }

            return CountLogicalLines(textBox.Text);
        }

        private int ResolveCaretByAnchor(TextBox textBox, PageTextSlice slice, int targetLine, bool moveUp)
        {
            var lineCount = GetLineCountSafe(textBox);
            var clampedLine = Math.Clamp(targetLine, 0, Math.Max(0, lineCount - 1));
            var lineStart = textBox.GetCharacterIndexFromLineIndex(clampedLine);
            if (lineStart < 0)
            {
                lineStart = moveUp ? slice.Text.Length : 0;
            }

            var lineRect = textBox.GetRectFromCharacterIndex(lineStart, true);
            var y = double.IsNaN(lineRect.Y) || double.IsInfinity(lineRect.Y)
                ? (clampedLine * 24d + 12d)
                : lineRect.Y + Math.Max(1d, lineRect.Height * 0.5d);

            var targetLocalOffset = textBox.GetCharacterIndexFromPoint(
                new System.Windows.Point(_verticalCaretAnchorX, y),
                true);

            if (targetLocalOffset < 0)
            {
                return Math.Clamp(lineStart, 0, slice.Text.Length);
            }

            return Math.Clamp(targetLocalOffset, 0, slice.Text.Length);
        }

        private static int GetDeleteLengthBackward(string text, int caretOffset)
        {
            if (caretOffset <= 0 || string.IsNullOrEmpty(text))
            {
                return 0;
            }

            if (caretOffset >= 2 &&
                text[caretOffset - 2] == '\r' &&
                text[caretOffset - 1] == '\n')
            {
                return 2;
            }

            return 1;
        }

        private static int GetDeleteLengthForward(string text, int startOffset)
        {
            if (startOffset < 0 || startOffset >= text.Length)
            {
                return 0;
            }

            if (startOffset + 1 < text.Length &&
                text[startOffset] == '\r' &&
                text[startOffset + 1] == '\n')
            {
                return 2;
            }

            return 1;
        }

        private static string ToEditorText(string? content)
        {
            return TextNormalization.NormalizeLineEndings(content)
                .Replace("\n", "\r\n", StringComparison.Ordinal);
        }

        private static int CountLogicalLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 1;
            }

            var count = 1;
            for (var index = 0; index < text.Length; index++)
            {
                if (text[index] == '\n')
                {
                    count++;
                }
            }

            return count;
        }

        private static double ClampToRange(double value, double min, double max)
        {
            if (max < min)
            {
                return min;
            }

            return Math.Clamp(value, min, max);
        }

        private static bool AreClose(double a, double b)
        {
            return Math.Abs(a - b) < 0.5;
        }

        private static T? FindVisualChild<T>(DependencyObject? root) where T : DependencyObject
        {
            if (root == null)
            {
                return null;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(root);
            for (var index = 0; index < childCount; index++)
            {
                var child = VisualTreeHelper.GetChild(root, index);
                if (child is T match)
                {
                    return match;
                }

                var nested = FindVisualChild<T>(child);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        private readonly struct TextMeasurement
        {
            public TextMeasurement(int lineCount, double extentHeight)
            {
                LineCount = lineCount;
                ExtentHeight = extentHeight;
            }

            public int LineCount { get; }

            public double ExtentHeight { get; }
        }

        private readonly struct PageTextSliceInfo
        {
            public PageTextSliceInfo(
                int pageNumber,
                int start,
                int fullLength,
                string text,
                string hiddenSuffix,
                bool showPageFeatures,
                double containerHeight,
                Thickness editorMargin,
                double topOffset)
            {
                PageNumber = pageNumber;
                Start = start;
                FullLength = fullLength;
                Text = text;
                HiddenSuffix = hiddenSuffix;
                ShowPageFeatures = showPageFeatures;
                ContainerHeight = containerHeight;
                EditorMargin = editorMargin;
                TopOffset = topOffset;
            }

            public int PageNumber { get; }

            public int Start { get; }

            public int FullLength { get; }

            public string Text { get; }

            public string HiddenSuffix { get; }

            public bool ShowPageFeatures { get; }

            public double ContainerHeight { get; }

            public Thickness EditorMargin { get; }

            public double TopOffset { get; }
        }

        private sealed class PageTextSlice : INotifyPropertyChanged
        {
            private int _pageNumber;
            private int _start;
            private int _fullLength;
            private string _text;
            private string _hiddenSuffix;
            private bool _showPageFeatures;
            private double _containerHeight;
            private Thickness _editorMargin;
            private double _topOffset;

            public PageTextSlice(PageTextSliceInfo info)
            {
                _pageNumber = info.PageNumber;
                _start = info.Start;
                _fullLength = info.FullLength;
                _text = info.Text;
                _hiddenSuffix = info.HiddenSuffix;
                _showPageFeatures = info.ShowPageFeatures;
                _containerHeight = info.ContainerHeight;
                _editorMargin = info.EditorMargin;
                _topOffset = info.TopOffset;
            }

            public event PropertyChangedEventHandler? PropertyChanged;

            public int PageNumber
            {
                get => _pageNumber;
                private set
                {
                    if (_pageNumber == value)
                    {
                        return;
                    }

                    _pageNumber = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PageNumber)));
                }
            }

            public int Start
            {
                get => _start;
                private set
                {
                    if (_start == value)
                    {
                        return;
                    }

                    _start = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Start)));
                }
            }

            public int FullLength
            {
                get => _fullLength;
                private set
                {
                    if (_fullLength == value)
                    {
                        return;
                    }

                    _fullLength = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FullLength)));
                }
            }

            public string Text
            {
                get => _text;
                private set
                {
                    if (string.Equals(_text, value, StringComparison.Ordinal))
                    {
                        return;
                    }

                    _text = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VisibleLength)));
                }
            }

            public string HiddenSuffix
            {
                get => _hiddenSuffix;
                private set
                {
                    if (string.Equals(_hiddenSuffix, value, StringComparison.Ordinal))
                    {
                        return;
                    }

                    _hiddenSuffix = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HiddenSuffix)));
                }
            }

            public bool ShowPageFeatures
            {
                get => _showPageFeatures;
                private set
                {
                    if (_showPageFeatures == value)
                    {
                        return;
                    }

                    _showPageFeatures = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowPageFeatures)));
                }
            }

            public double ContainerHeight
            {
                get => _containerHeight;
                private set
                {
                    if (AreClose(_containerHeight, value))
                    {
                        return;
                    }

                    _containerHeight = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ContainerHeight)));
                }
            }

            public Thickness EditorMargin
            {
                get => _editorMargin;
                private set
                {
                    if (ThicknessEquals(_editorMargin, value))
                    {
                        return;
                    }

                    _editorMargin = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditorMargin)));
                }
            }

            public double TopOffset
            {
                get => _topOffset;
                private set
                {
                    if (AreClose(_topOffset, value))
                    {
                        return;
                    }

                    _topOffset = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TopOffset)));
                }
            }

            public int VisibleLength => Text.Length;

            public void UpdateFrom(PageTextSliceInfo info, bool suppressTextUpdate)
            {
                PageNumber = info.PageNumber;
                Start = info.Start;
                FullLength = info.FullLength;
                HiddenSuffix = info.HiddenSuffix;
                ShowPageFeatures = info.ShowPageFeatures;
                ContainerHeight = info.ContainerHeight;
                EditorMargin = info.EditorMargin;
                TopOffset = info.TopOffset;

                if (!suppressTextUpdate)
                {
                    Text = info.Text;
                    return;
                }

                _text = info.Text;
            }

            private static bool ThicknessEquals(Thickness a, Thickness b)
            {
                return AreClose(a.Left, b.Left) &&
                       AreClose(a.Top, b.Top) &&
                       AreClose(a.Right, b.Right) &&
                       AreClose(a.Bottom, b.Bottom);
            }
        }
    }
}
