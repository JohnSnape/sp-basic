// Which files are QuickBASIC, and the names and default looks of the BASIC colors (they appear in
// Tools > Options > Environment > Fonts and Colors, where they can be changed).
using System.ComponentModel.Composition;
using System.Windows.Media;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace SpBasic.Editor
{
    internal static class BasicContentType
    {
        public const string Name = "SPQuickBasic";

        [Export]
        [Name(Name)]
        [BaseDefinition("code")]
        internal static ContentTypeDefinition Definition = null;

        [Export] [FileExtension(".bas")] [ContentType(Name)]
        internal static FileExtensionToContentTypeDefinition Bas = null;

        [Export] [FileExtension(".bi")] [ContentType(Name)]
        internal static FileExtensionToContentTypeDefinition Bi = null;
    }

    internal static class BasicClassifications
    {
        public const string Label = "QBasic.Label";
        public const string Function = "QBasic.Function";
        public const string Metacommand = "QBasic.Metacommand";

        [Export] [Name(Label)] [BaseDefinition(PredefinedClassificationTypeNames.Number)]
        internal static ClassificationTypeDefinition LabelType = null;

        [Export] [Name(Function)] [BaseDefinition(PredefinedClassificationTypeNames.Identifier)]
        internal static ClassificationTypeDefinition FunctionType = null;

        [Export] [Name(Metacommand)] [BaseDefinition(PredefinedClassificationTypeNames.PreprocessorKeyword)]
        internal static ClassificationTypeDefinition MetacommandType = null;
    }

    [Export(typeof(EditorFormatDefinition))]
    [ClassificationType(ClassificationTypeNames = BasicClassifications.Label)]
    [Name(BasicClassifications.Label)]
    [UserVisible(true)]
    [Order(After = Priority.High)]
    internal sealed class LabelFormat : ClassificationFormatDefinition
    {
        public LabelFormat() { DisplayName = "QBasic Line Number / Label"; IsBold = true; }
    }

    [Export(typeof(EditorFormatDefinition))]
    [ClassificationType(ClassificationTypeNames = BasicClassifications.Function)]
    [Name(BasicClassifications.Function)]
    [UserVisible(true)]
    [Order(After = Priority.High)]
    internal sealed class FunctionFormat : ClassificationFormatDefinition
    {
        public FunctionFormat() { DisplayName = "QBasic Built-in Function"; IsItalic = true; }
    }

    // gray-blue works on both the light and the dark theme
    [Export(typeof(EditorFormatDefinition))]
    [ClassificationType(ClassificationTypeNames = BasicClassifications.Metacommand)]
    [Name(BasicClassifications.Metacommand)]
    [UserVisible(true)]
    [Order(After = Priority.High)]
    internal sealed class MetacommandFormat : ClassificationFormatDefinition
    {
        public MetacommandFormat()
        {
            DisplayName = "QBasic Metacommand ('$INCLUDE, '$DYNAMIC)";
            ForegroundColor = Color.FromRgb(0x60, 0x80, 0xC0);
            IsBold = true;
        }
    }
}
