using System;

namespace ConceptCanvas.TextEditor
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
    }
}
