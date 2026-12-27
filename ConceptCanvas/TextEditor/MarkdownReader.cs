using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Windows;
using System.Windows.Documents;
using FontFamily = System.Windows.Media.FontFamily;
using Md = Markdig.Extensions.Tables;
using Inline = System.Windows.Documents.Inline;

namespace ConceptCanvas.TextEditor;

// Only create WPF text elements. Never execute HTML, follow links or fetch images.
internal static class MarkdownReader
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml().UsePipeTables().UseEmphasisExtras().Build();
    private static readonly FontFamily Mono = new("Consolas, Microsoft YaHei UI");

    internal static FlowDocument Render(string source, double size)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = size, PagePadding = new Thickness(0),
            TextAlignment = TextAlignment.Left
        };
        document.SetResourceReference(FlowDocument.ForegroundProperty, "Brush.TextPrimary");
        Blocks(Markdown.Parse(source, Pipeline), document.Blocks, size);
        return document;
    }

    // Keep Markdown context (references, lists, tables) intact. Only WPF layout is split.
    internal sealed record Part(MarkdownDocument Document, int Start, int Count, double FontSize)
    {
        private IEnumerable<Markdig.Syntax.Block> Slice()
        {
            for (int n = Start; n < Start + Count; n++) yield return Document[n];
        }

        internal FlowDocument Render()
        {
            var result = new FlowDocument { FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontSize = FontSize, PagePadding = new Thickness(0, 0, 8, 0), TextAlignment = TextAlignment.Left };
            result.SetResourceReference(FlowDocument.ForegroundProperty, "Brush.TextPrimary");
            Blocks(Slice(), result.Blocks, FontSize);
            return result;
        }
    }

    internal static IEnumerable<Part> Parts(string source, double size)
    {
        var doc = Markdown.Parse(source, Pipeline);
        for (int start = 0; start < doc.Count;)
        {
            int end = start + 1;
            while (end < doc.Count && end - start < 12 && doc[end].Span.End - doc[start].Span.Start < 1000)
                end++;
            yield return new Part(doc, start, end - start, size);
            start = end;
        }
    }

    private static void Blocks(IEnumerable<Markdig.Syntax.Block> source, BlockCollection output, double size)
    {
        foreach (var block in source)
        {
            switch (block)
            {
                case Md.Table grid:
                    output.Add(RenderTable(grid, size));
                    break;
                case QuoteBlock quote:
                    var section = new Section { BorderThickness = new Thickness(3,0,0,0),
                        Padding = new Thickness(14,2,6,2), Margin = new Thickness(0,6,0,12) };
                    section.SetResourceReference(Section.BorderBrushProperty, "Brush.TabHighlight");
                    section.SetResourceReference(Section.ForegroundProperty, "Brush.TextSecondary");
                    Blocks(quote, section.Blocks, size);
                    output.Add(section);
                    break;
                case ListBlock items:
                    var list = new List { MarkerStyle = items.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Padding = new Thickness(30,0,0,0), Margin = new Thickness(0,4,0,8) };
                    if (int.TryParse(items.OrderedStart, out int start) && start > 0) list.StartIndex = start;
                    foreach (ListItemBlock item in items)
                    {
                        var li = new ListItem();
                        Blocks(item, li.Blocks, size);
                        list.ListItems.Add(li);
                    }
                    output.Add(list);
                    break;
                case CodeBlock code:
                    var pre = new Paragraph(new Run(code.Lines.ToString())) { FontFamily = Mono,
                        Padding = new Thickness(14,10,14,10), Margin = new Thickness(0,6,0,12) };
                    pre.SetResourceReference(Paragraph.BackgroundProperty, "Brush.ButtonHoverBackground");
                    output.Add(pre);
                    break;
                case ThematicBreakBlock:
                    var rule = new Paragraph { BorderThickness = new Thickness(0,1,0,0), FontSize = 1 };
                    rule.SetResourceReference(Paragraph.BorderBrushProperty, "Brush.TabStripBorder");
                    output.Add(rule);
                    break;
                case LeafBlock leaf when leaf.Inline != null:
                    var paragraph = new Paragraph { Margin = new Thickness(0,3,0,9) };
                    if (leaf is HeadingBlock heading)
                    {
                        paragraph.FontWeight = FontWeights.SemiBold;
                        paragraph.FontSize = size * (heading.Level switch { 1 => 1.85, 2 => 1.5, 3 => 1.25, _ => 1.1 });
                        paragraph.Margin = new Thickness(0, output.FirstBlock == null ? 0 : 16, 0, 8);
                    }
                    Inlines(leaf.Inline, paragraph.Inlines);
                    output.Add(paragraph);
                    break;
            }
        }
    }

    private static Table RenderTable(Md.Table source, double size)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0,6,0,14) };
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        foreach (Md.TableRow row in source)
        {
            var result = new TableRow();
            if (row.IsHeader)
            {
                result.FontWeight = FontWeights.SemiBold;
                result.SetResourceReference(TableRow.BackgroundProperty, "Brush.ButtonHoverBackground");
            }
            foreach (Md.TableCell cell in row)
            {
                var box = new TableCell { Padding = new Thickness(8,4,8,0), BorderThickness = new Thickness(0,0,0,1) };
                box.SetResourceReference(TableCell.BorderBrushProperty, "Brush.TabStripBorder");
                Blocks(cell, box.Blocks, size);
                result.Cells.Add(box);
            }
            group.Rows.Add(result);
        }
        return table;
    }

    private static void Inlines(ContainerInline source, InlineCollection output)
    {
        foreach (var part in source)
        {
            switch (part)
            {
                case LiteralInline text: output.Add(new Run(text.Content.ToString())); break;
                case HtmlEntityInline entity: output.Add(new Run(entity.Transcoded.ToString())); break;
                case LineBreakInline: output.Add(new LineBreak()); break;
                case AutolinkInline url: output.Add(new Run(url.Url)); break;
                case CodeInline code:
                    var run = new Run(code.Content) { FontFamily = Mono };
                    run.SetResourceReference(Inline.BackgroundProperty, "Brush.ButtonHoverBackground");
                    output.Add(run);
                    break;
                case ContainerInline nested:
                    Span span = new();
                    if (nested is LinkInline link)
                    {
                        span.ToolTip = link.Url;
                        span.SetResourceReference(Inline.ForegroundProperty, "Brush.TabHighlight");
                        if (link.IsImage) span.Inlines.Add(new Run("图片 · "));
                        else span.TextDecorations = TextDecorations.Underline;
                    }
                    if (nested is EmphasisInline em)
                    {
                        if (em.DelimiterChar == '~') span.TextDecorations = TextDecorations.Strikethrough;
                        else if (em.DelimiterCount >= 2) span.FontWeight = FontWeights.Bold;
                        else span.FontStyle = FontStyles.Italic;
                    }
                    Inlines(nested, span.Inlines);
                    output.Add(span);
                    break;
            }
        }
    }
}
