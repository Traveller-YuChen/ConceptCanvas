using System;
using System.Collections.Generic;

namespace ConceptCanvas.Domain.Text
{
    public enum VisualLineBreakKind
    {
        None,
        SoftWrap,
        HardBreak
    }

    public readonly record struct LogicalLine(
        int LineIndex,
        int StartOffset,
        int Length,
        bool EndsWithHardBreak,
        string Text);

    public readonly record struct VisualLine(
        int LogicalLineIndex,
        int VisualIndexInLogicalLine,
        int StartOffset,
        int Length,
        string Text,
        VisualLineBreakKind BreakKind);

    public sealed class LogicalLineWindow
    {
        public LogicalLineWindow(int startLine, int endLineExclusive, int totalLineCount, long documentVersion, IReadOnlyList<LogicalLine> lines)
        {
            StartLine = startLine;
            EndLineExclusive = endLineExclusive;
            TotalLineCount = totalLineCount;
            DocumentVersion = documentVersion;
            Lines = lines;
        }

        public int StartLine { get; }

        public int EndLineExclusive { get; }

        public int TotalLineCount { get; }

        public long DocumentVersion { get; }

        public IReadOnlyList<LogicalLine> Lines { get; }
    }

    public sealed class VisualLineWindow
    {
        public VisualLineWindow(
            int logicalStartLine,
            int logicalEndLineExclusive,
            int totalLogicalLineCount,
            int wrapColumn,
            long documentVersion,
            IReadOnlyList<VisualLine> lines)
        {
            LogicalStartLine = logicalStartLine;
            LogicalEndLineExclusive = logicalEndLineExclusive;
            TotalLogicalLineCount = totalLogicalLineCount;
            WrapColumn = wrapColumn;
            DocumentVersion = documentVersion;
            Lines = lines;
        }

        public int LogicalStartLine { get; }

        public int LogicalEndLineExclusive { get; }

        public int TotalLogicalLineCount { get; }

        public int WrapColumn { get; }

        public long DocumentVersion { get; }

        public IReadOnlyList<VisualLine> Lines { get; }
    }

    public sealed class TextLineBuffer
    {
        private readonly PieceTableDocument _document;
        private readonly int _defaultOverscanLines;

        private long _cachedVersion = -1;
        private int _cachedStartLine;
        private int _cachedEndLineExclusive;
        private int _cachedTotalLineCount = 1;
        private List<LogicalLine> _cachedLines = new();

        public TextLineBuffer(PieceTableDocument document, int defaultOverscanLines = 120)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _defaultOverscanLines = Math.Max(0, defaultOverscanLines);
        }

        public void Invalidate()
        {
            _cachedVersion = -1;
            _cachedStartLine = 0;
            _cachedEndLineExclusive = 0;
            _cachedTotalLineCount = 1;
            _cachedLines = new List<LogicalLine>();
        }

        public int GetTotalLineCount()
        {
            EnsureLineCache(0, 1);
            return _cachedTotalLineCount;
        }

        public LogicalLineWindow GetLogicalWindow(int firstVisibleLine, int visibleLineCount, int? overscanLines = null)
        {
            if (firstVisibleLine < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(firstVisibleLine));
            }

            var visibleCount = Math.Max(1, visibleLineCount);
            var overscan = Math.Max(0, overscanLines ?? _defaultOverscanLines);

            EnsureLineCache(0, 1);
            var clampedVisibleStart = Math.Min(firstVisibleLine, Math.Max(0, _cachedTotalLineCount - 1));
            var windowStart = Math.Max(0, clampedVisibleStart - overscan);
            var windowEnd = clampedVisibleStart + visibleCount + overscan;

            EnsureLineCache(windowStart, windowEnd);

            var effectiveEnd = Math.Min(windowEnd, _cachedTotalLineCount);
            var output = SliceCachedLines(windowStart, effectiveEnd);
            return new LogicalLineWindow(windowStart, effectiveEnd, _cachedTotalLineCount, _document.Version, output);
        }

        public VisualLineWindow GetVisualWindow(
            int firstVisibleLine,
            int visibleLineCount,
            int wrapColumn,
            int? overscanLines = null)
        {
            if (wrapColumn <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(wrapColumn));
            }

            var logicalWindow = GetLogicalWindow(firstVisibleLine, visibleLineCount, overscanLines);
            var visuals = new List<VisualLine>();

            foreach (var line in logicalWindow.Lines)
            {
                if (line.Length == 0)
                {
                    visuals.Add(new VisualLine(
                        line.LineIndex,
                        0,
                        line.StartOffset,
                        0,
                        string.Empty,
                        line.EndsWithHardBreak ? VisualLineBreakKind.HardBreak : VisualLineBreakKind.None));
                    continue;
                }

                var consumed = 0;
                var visualIndex = 0;
                while (consumed < line.Length)
                {
                    var segmentLength = Math.Min(wrapColumn, line.Length - consumed);
                    var segmentText = line.Text.Substring(consumed, segmentLength);
                    var isLastSegment = consumed + segmentLength >= line.Length;
                    var breakKind = isLastSegment
                        ? (line.EndsWithHardBreak ? VisualLineBreakKind.HardBreak : VisualLineBreakKind.None)
                        : VisualLineBreakKind.SoftWrap;

                    visuals.Add(new VisualLine(
                        line.LineIndex,
                        visualIndex,
                        line.StartOffset + consumed,
                        segmentLength,
                        segmentText,
                        breakKind));

                    consumed += segmentLength;
                    visualIndex++;
                }
            }

            return new VisualLineWindow(
                logicalWindow.StartLine,
                logicalWindow.EndLineExclusive,
                logicalWindow.TotalLineCount,
                wrapColumn,
                logicalWindow.DocumentVersion,
                visuals);
        }

        private void EnsureLineCache(int windowStartLine, int windowEndLineExclusive)
        {
            var targetStart = Math.Max(0, windowStartLine);
            var targetEnd = Math.Max(targetStart + 1, windowEndLineExclusive);

            if (_cachedVersion == _document.Version &&
                targetStart >= _cachedStartLine &&
                targetEnd <= _cachedEndLineExclusive)
            {
                return;
            }

            RebuildCache(targetStart, targetEnd);
        }

        private void RebuildCache(int targetStartLine, int targetEndLineExclusive)
        {
            var text = _document.GetText();
            var lines = new List<LogicalLine>();

            var lineIndex = 0;
            var lineStart = 0;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\n')
                {
                    continue;
                }

                var length = i - lineStart;
                if (lineIndex >= targetStartLine && lineIndex < targetEndLineExclusive)
                {
                    lines.Add(new LogicalLine(
                        lineIndex,
                        lineStart,
                        length,
                        true,
                        text.Substring(lineStart, length)));
                }

                lineIndex++;
                lineStart = i + 1;
            }

            var finalLength = text.Length - lineStart;
            if (lineIndex >= targetStartLine && lineIndex < targetEndLineExclusive)
            {
                lines.Add(new LogicalLine(
                    lineIndex,
                    lineStart,
                    finalLength,
                    false,
                    text.Substring(lineStart, finalLength)));
            }

            _cachedTotalLineCount = lineIndex + 1;
            _cachedVersion = _document.Version;
            _cachedStartLine = targetStartLine;
            _cachedEndLineExclusive = Math.Min(targetEndLineExclusive, _cachedTotalLineCount);
            _cachedLines = lines;
        }

        private IReadOnlyList<LogicalLine> SliceCachedLines(int startLine, int endLineExclusive)
        {
            var effectiveStart = Math.Max(startLine, _cachedStartLine);
            var effectiveEnd = Math.Min(endLineExclusive, _cachedEndLineExclusive);
            var count = Math.Max(0, effectiveEnd - effectiveStart);
            if (count == 0)
            {
                return Array.Empty<LogicalLine>();
            }

            var offset = effectiveStart - _cachedStartLine;
            return _cachedLines.GetRange(offset, count);
        }
    }
}
