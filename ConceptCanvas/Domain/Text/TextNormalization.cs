using System;

namespace ConceptCanvas.Domain.Text
{
    public static class TextNormalization
    {
        public static string NormalizeLineEndings(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (!text.Contains('\r'))
            {
                return text;
            }

            return text
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
        }

        public static string FromRichTextBoxText(string? editorText)
        {
            if (string.IsNullOrEmpty(editorText))
            {
                return string.Empty;
            }

            var value = editorText;
            // RichTextBox always appends one terminal paragraph break;
            // trimming exactly one keeps user-entered final newline intact.
            if (value.EndsWith("\r\n", StringComparison.Ordinal))
            {
                value = value[..^2];
            }

            return NormalizeLineEndings(value);
        }

        public static string ToRichTextBoxText(string? normalizedText)
        {
            var value = NormalizeLineEndings(normalizedText);
            return value.Replace("\n", "\r\n", StringComparison.Ordinal);
        }
    }
}
