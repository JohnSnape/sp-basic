// Syntax colors: each line goes through Core.BasicScanner.
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using SpBasic.Editor.Core;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace SpBasic.Editor
{
    [Export(typeof(IClassifierProvider))]
    [ContentType(BasicContentType.Name)]
    internal sealed class BasicClassifierProvider : IClassifierProvider
    {
        [Import] internal IClassificationTypeRegistryService Registry = null;
        [Import] internal IStandardClassificationService Standard = null;

        public IClassifier GetClassifier(ITextBuffer buffer)
            => buffer.Properties.GetOrCreateSingletonProperty(() => new BasicClassifier(Registry, Standard));
    }

    internal sealed class BasicClassifier : IClassifier
    {
        readonly IClassificationType[] types;

        public BasicClassifier(IClassificationTypeRegistryService registry, IStandardClassificationService std)
        {
            types = new IClassificationType[Enum.GetValues(typeof(TokenKind)).Length];
            types[(int)TokenKind.Label] = registry.GetClassificationType(BasicClassifications.Label);
            types[(int)TokenKind.Function] = registry.GetClassificationType(BasicClassifications.Function);
            types[(int)TokenKind.Metacommand] = registry.GetClassificationType(BasicClassifications.Metacommand);
            types[(int)TokenKind.Comment] = std.Comment;
            types[(int)TokenKind.Keyword] = std.Keyword;
            types[(int)TokenKind.String] = std.StringLiteral;
            types[(int)TokenKind.Number] = std.NumberLiteral;
            types[(int)TokenKind.Operator] = std.Operator;
            types[(int)TokenKind.Identifier] = std.Identifier;
        }

#pragma warning disable CS0067 // each line's colors depend on that line only, so nothing else changes
        public event EventHandler<ClassificationChangedEventArgs> ClassificationChanged;
#pragma warning restore CS0067

        public IList<ClassificationSpan> GetClassificationSpans(SnapshotSpan span)
        {
            var result = new List<ClassificationSpan>();
            var snapshot = span.Snapshot;
            int first = snapshot.GetLineNumberFromPosition(span.Start);
            int last = snapshot.GetLineNumberFromPosition(span.End);
            for (int n = first; n <= last; n++)
            {
                var line = snapshot.GetLineFromLineNumber(n);
                if (line.Length == 0) continue;
                foreach (var t in BasicScanner.ScanLine(line.GetText()))
                {
                    var s = new SnapshotSpan(snapshot, line.Start + t.Start, t.Length);
                    if (s.IntersectsWith(span)) result.Add(new ClassificationSpan(s, types[(int)t.Kind]));
                }
            }
            return result;
        }
    }
}
