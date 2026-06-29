using System;

namespace ConceptCanvas.Domain.Text
{
    public sealed class TextPageDocument
    {
        public TextPageDocument(string? initialText, int defaultWindowOverscanLines = 120)
        {
            Storage = new PieceTableDocument(initialText);
            LineBuffer = new TextLineBuffer(Storage, defaultWindowOverscanLines);
        }

        public PieceTableDocument Storage { get; }

        public TextLineBuffer LineBuffer { get; }

        public long Version => Storage.Version;

        public string Content => Storage.GetText();

        public bool CanUndo => Storage.CanUndo;

        public bool CanRedo => Storage.CanRedo;

        public TextMutationResult ReplaceFromExternalText(string? fullText)
        {
            var normalized = TextNormalization.NormalizeLineEndings(fullText);
            var current = Storage.GetText();
            if (string.Equals(current, normalized, StringComparison.Ordinal))
            {
                return TextMutationResult.None(Storage.Version);
            }

            ComputeSingleRangeReplace(current, normalized, out var start, out var deleteLength, out var insertedText);
            var mutation = Storage.Replace(start, deleteLength, insertedText);
            if (mutation.HasChanges)
            {
                LineBuffer.Invalidate();
            }

            return mutation;
        }

        public TextMutationResult Replace(int start, int deleteLength, string? insertedText)
        {
            var mutation = Storage.Replace(start, deleteLength, insertedText);
            if (mutation.HasChanges)
            {
                LineBuffer.Invalidate();
            }

            return mutation;
        }

        public TextMutationResult Undo()
        {
            var mutation = Storage.Undo();
            if (mutation.HasChanges)
            {
                LineBuffer.Invalidate();
            }

            return mutation;
        }

        public TextMutationResult Redo()
        {
            var mutation = Storage.Redo();
            if (mutation.HasChanges)
            {
                LineBuffer.Invalidate();
            }

            return mutation;
        }

        private static void ComputeSingleRangeReplace(
            string original,
            string target,
            out int start,
            out int deleteLength,
            out string insertedText)
        {
            var prefixLength = 0;
            var minLength = Math.Min(original.Length, target.Length);
            while (prefixLength < minLength && original[prefixLength] == target[prefixLength])
            {
                prefixLength++;
            }

            var originalSuffix = original.Length - 1;
            var targetSuffix = target.Length - 1;
            while (originalSuffix >= prefixLength &&
                   targetSuffix >= prefixLength &&
                   original[originalSuffix] == target[targetSuffix])
            {
                originalSuffix--;
                targetSuffix--;
            }

            start = prefixLength;
            deleteLength = Math.Max(0, originalSuffix - prefixLength + 1);
            var insertLength = Math.Max(0, targetSuffix - prefixLength + 1);
            insertedText = insertLength == 0
                ? string.Empty
                : target.Substring(prefixLength, insertLength);
        }
    }
}
