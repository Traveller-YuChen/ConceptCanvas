using System;
using System.Collections.Generic;
using System.Text;

namespace ConceptCanvas.TextEditor
{
    public enum PieceSource
    {
        Original,
        Added
    }

    public readonly record struct PieceDescriptor(PieceSource Source, int Start, int Length);

    public readonly record struct TextMutationResult(
        bool HasChanges,
        int Start,
        int DeletedLength,
        int InsertedLength,
        long Version)
    {
        public static TextMutationResult None(long version)
        {
            return new TextMutationResult(false, 0, 0, 0, version);
        }
    }

    public sealed class PieceTableDocument
    {
        private readonly string _originalBuffer;
        private readonly StringBuilder _addedBuffer = new();

        private List<Piece> _pieces;
        private string? _cachedText;
        private long _cachedTextVersion = -1;

        public PieceTableDocument(string? initialText)
        {
            _originalBuffer = initialText ?? string.Empty;
            _pieces = _originalBuffer.Length > 0
                ? new List<Piece> { new Piece(PieceSource.Original, 0, _originalBuffer.Length) }
                : new List<Piece>();

            Length = _originalBuffer.Length;
            Version = 0;
        }

        public long Version { get; private set; }

        public int Length { get; private set; }

        public IReadOnlyList<PieceDescriptor> GetPiecesSnapshot()
        {
            var copy = new List<PieceDescriptor>(_pieces.Count);
            foreach (var piece in _pieces)
            {
                copy.Add(new PieceDescriptor(piece.Source, piece.Start, piece.Length));
            }

            return copy;
        }

        public string GetText()
        {
            if (_cachedTextVersion == Version && _cachedText != null)
            {
                return _cachedText;
            }

            if (Length == 0)
            {
                _cachedText = string.Empty;
                _cachedTextVersion = Version;
                return _cachedText;
            }

            var builder = new StringBuilder(Length);
            foreach (var piece in _pieces)
            {
                if (piece.Source == PieceSource.Original)
                    builder.Append(_originalBuffer, piece.Start, piece.Length);
                else
                    builder.Append(_addedBuffer, piece.Start, piece.Length);
            }

            _cachedText = builder.ToString();
            _cachedTextVersion = Version;
            return _cachedText;
        }

        public TextMutationResult Insert(int offset, string? text)
        {
            return Replace(offset, 0, text);
        }

        public TextMutationResult Delete(int start, int length)
        {
            return Replace(start, length, string.Empty);
        }

        public TextMutationResult Replace(int start, int deleteLength, string? insertedText)
        {
            if (start < 0 || start > Length)
            {
                throw new ArgumentOutOfRangeException(nameof(start));
            }

            if (deleteLength < 0 || start + deleteLength > Length)
            {
                throw new ArgumentOutOfRangeException(nameof(deleteLength));
            }

            var insertion = insertedText ?? string.Empty;
            if (deleteLength == 0 && insertion.Length == 0)
            {
                return TextMutationResult.None(Version);
            }

            Piece? insertedPiece = null;
            if (insertion.Length > 0)
            {
                var addStart = _addedBuffer.Length;
                _addedBuffer.Append(insertion);
                insertedPiece = new Piece(PieceSource.Added, addStart, insertion.Length);
            }

            var replaced = ReplaceRange(_pieces, start, deleteLength, insertedPiece);
            _pieces = MergeAdjacentPieces(replaced);

            Length = Length - deleteLength + insertion.Length;
            TouchVersion();

            return new TextMutationResult(
                true,
                start,
                deleteLength,
                insertion.Length,
                Version);
        }

        private static List<Piece> ReplaceRange(
            IReadOnlyList<Piece> sourcePieces,
            int start,
            int deleteLength,
            Piece? insertedPiece)
        {
            var end = start + deleteLength;
            var output = new List<Piece>(sourcePieces.Count + (insertedPiece.HasValue ? 1 : 0) + 2);
            var inserted = false;
            var cursor = 0;

            for (var i = 0; i < sourcePieces.Count; i++)
            {
                var piece = sourcePieces[i];
                var pieceStart = cursor;
                var pieceEnd = pieceStart + piece.Length;

                if (pieceEnd <= start)
                {
                    output.Add(piece);
                }
                else if (pieceStart >= end)
                {
                    if (!inserted && insertedPiece.HasValue)
                    {
                        output.Add(insertedPiece.Value);
                        inserted = true;
                    }

                    output.Add(piece);
                }
                else
                {
                    if (pieceStart < start)
                    {
                        var leftLength = start - pieceStart;
                        output.Add(piece.Slice(0, leftLength));
                    }

                    if (pieceEnd > end)
                    {
                        if (!inserted && insertedPiece.HasValue)
                        {
                            output.Add(insertedPiece.Value);
                            inserted = true;
                        }

                        var rightStart = end - pieceStart;
                        var rightLength = pieceEnd - end;
                        output.Add(piece.Slice(rightStart, rightLength));
                    }
                }

                cursor = pieceEnd;
            }

            if (!inserted && insertedPiece.HasValue)
            {
                output.Add(insertedPiece.Value);
            }

            return output;
        }

        private static List<Piece> MergeAdjacentPieces(IReadOnlyList<Piece> input)
        {
            if (input.Count == 0)
            {
                return new List<Piece>();
            }

            var merged = new List<Piece>(input.Count);
            for (var i = 0; i < input.Count; i++)
            {
                var current = input[i];
                if (current.Length == 0)
                {
                    continue;
                }

                if (merged.Count == 0)
                {
                    merged.Add(current);
                    continue;
                }

                var previous = merged[^1];
                if (previous.Source == current.Source && previous.Start + previous.Length == current.Start)
                {
                    merged[^1] = new Piece(previous.Source, previous.Start, previous.Length + current.Length);
                }
                else
                {
                    merged.Add(current);
                }
            }

            return merged;
        }

        private void TouchVersion()
        {
            Version++;
            _cachedText = null;
            _cachedTextVersion = -1;
        }

        private readonly record struct Piece(PieceSource Source, int Start, int Length)
        {
            public Piece Slice(int relativeStart, int length)
            {
                return new Piece(Source, Start + relativeStart, length);
            }
        }
    }
}
