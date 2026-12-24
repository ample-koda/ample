#pragma warning disable VSSDK007
using System.ComponentModel.Composition;
using System.Windows.Media;
using Ample.Language.Highlighting;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace Ample.VisualStudio;

/// <summary>
/// The colours of the AMPLE editor for Visual Studio: one set for a dark and one for a light theme (the palette of the web
/// editor), each kind of token a classification that the person can still change in Tools > Options > Environment > Fonts and Colors.
/// The person can switch the palette off: then Visual Studio's own colours (from the TextMate grammar) show.
/// </summary>
internal static class AmplePalette
{
    internal const string Comment = AmpleTokens.Comment;
    internal const string Str = AmpleTokens.Str;
    internal const string Number = AmpleTokens.Number;
    internal const string Unit = AmpleTokens.Unit;
    internal const string Keyword = AmpleTokens.Keyword;
    internal const string Directive = AmpleTokens.Directive;
    internal const string Control = AmpleTokens.Control;
    internal const string BlockType = AmpleTokens.BlockType;
    internal const string Declaration = AmpleTokens.Declaration;
    internal const string Reference = AmpleTokens.Reference;
    internal const string Property = AmpleTokens.Property;
    internal const string Function = AmpleTokens.Function;
    internal const string Helper = AmpleTokens.Helper;
    internal const string HelperDeclaration = AmpleTokens.HelperDeclaration;
    internal const string Variable = AmpleTokens.Variable;
    internal const string Constant = AmpleTokens.Constant;
    internal const string Operator = AmpleTokens.Operator;
    internal const string Punctuation = AmpleTokens.Punctuation;
    internal const string Version = AmpleTokens.Version;

    internal static readonly string[] All =
    [
        Comment, Str, Number, Unit, Keyword, Directive, Control, BlockType, Declaration, Reference, Property, Function, Helper, Constant, Operator, Punctuation, Version,
        HelperDeclaration, Variable,
    ];

    private static readonly string SettingFile = System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Ample", "vs-palette.txt");

    /// <summary>Raised when the person switches the palette, so open editors paint again.</summary>
    internal static event System.EventHandler? Changed;

    /// <summary>Whether the AMPLE palette is on (the default); off means Visual Studio's own colours.</summary>
    internal static bool Enabled
    {
        get
        {
            try { return !System.IO.File.Exists(SettingFile) || System.IO.File.ReadAllText(SettingFile).Trim() != "vs"; }
            catch (System.IO.IOException) { return true; }
        }
    }

    internal static void SetEnabled(bool enabled)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingFile)!);
            System.IO.File.WriteAllText(SettingFile, enabled ? "ample" : "vs");
        }
        catch (System.IO.IOException)
        {
            return;
        }

        Changed?.Invoke(null, System.EventArgs.Empty);
    }

    /// <summary>Whether the theme of Visual Studio is dark (the background of tool windows is dark).</summary>
    internal static bool IsDarkTheme()
    {
        System.Drawing.Color back = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey);
        return (back.R * 299 + back.G * 587 + back.B * 114) / 1000 < 128;
    }

    /// <summary>The colour of one kind of token in the current theme: the colours of the web editor (spec/highlighting.json).</summary>
    internal static Color ColorOf(string kind, bool dark)
    {
        HighlightLook look = AmpleTokens.LookOf(kind);
        int rgb = dark ? look.Rgb : look.LightRgb;
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}

/// <summary>The base of the colour definitions: takes the colour of its kind for the current theme and follows theme changes.</summary>
internal abstract class AmpleFormat : ClassificationFormatDefinition
{
    private readonly string kind;

    protected AmpleFormat(string kind, string displayName)
    {
        this.kind = kind;
        DisplayName = displayName;
        HighlightLook look = AmpleTokens.LookOf(kind);
        IsBold = AmpleTokens.IsBold(look);
        IsItalic = look.Italic;
        // never ask the theme while this part is being composed (that can run on a background thread while the UI thread waits for it):
        // start with the dark colours, then take the real theme on the UI thread
        ForegroundColor = AmplePalette.ColorOf(kind, true);
        ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            Apply();
            VSColorTheme.ThemeChanged += _ => Apply();
        }).FileAndForget("ample/palette");
    }

    private void Apply()
    {
        ForegroundColor = AmplePalette.ColorOf(kind, AmplePalette.IsDarkTheme());
        AmpleLog.Write($"palette: {kind} = {ForegroundColor}");
    }
}

internal static class AmpleClassificationTypes
{
    [Export] [Name(AmplePalette.Comment)] internal static ClassificationTypeDefinition CommentType = null!;
    [Export] [Name(AmplePalette.Str)] internal static ClassificationTypeDefinition StringType = null!;
    [Export] [Name(AmplePalette.Number)] internal static ClassificationTypeDefinition NumberType = null!;
    [Export] [Name(AmplePalette.Keyword)] internal static ClassificationTypeDefinition KeywordType = null!;
    [Export] [Name(AmplePalette.Directive)] internal static ClassificationTypeDefinition DirectiveType = null!;
    [Export] [Name(AmplePalette.BlockType)] internal static ClassificationTypeDefinition BlockTypeType = null!;
    [Export] [Name(AmplePalette.Declaration)] internal static ClassificationTypeDefinition DeclarationType = null!;
    [Export] [Name(AmplePalette.Reference)] internal static ClassificationTypeDefinition ReferenceType = null!;
    [Export] [Name(AmplePalette.Property)] internal static ClassificationTypeDefinition PropertyType = null!;
    [Export] [Name(AmplePalette.Operator)] internal static ClassificationTypeDefinition OperatorType = null!;
    [Export] [Name(AmplePalette.Punctuation)] internal static ClassificationTypeDefinition PunctuationType = null!;
    [Export] [Name(AmplePalette.Version)] internal static ClassificationTypeDefinition VersionType = null!;
    [Export] [Name(AmplePalette.Unit)] internal static ClassificationTypeDefinition UnitType = null!;
    [Export] [Name(AmplePalette.Control)] internal static ClassificationTypeDefinition ControlType = null!;
    [Export] [Name(AmplePalette.Function)] internal static ClassificationTypeDefinition FunctionType = null!;
    [Export] [Name(AmplePalette.Helper)] internal static ClassificationTypeDefinition HelperType = null!;
    [Export] [Name(AmplePalette.HelperDeclaration)] internal static ClassificationTypeDefinition HelperDeclarationType = null!;
    [Export] [Name(AmplePalette.Variable)] internal static ClassificationTypeDefinition VariableType = null!;
    [Export] [Name(AmplePalette.Constant)] internal static ClassificationTypeDefinition ConstantType = null!;
}

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Comment)] [Name("AMPLE comment")] [UserVisible(true)]
internal sealed class AmpleCommentFormat() : AmpleFormat(AmplePalette.Comment, "AMPLE comment");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Str)] [Name("AMPLE string")] [UserVisible(true)]
internal sealed class AmpleStringFormat() : AmpleFormat(AmplePalette.Str, "AMPLE string");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Number)] [Name("AMPLE number")] [UserVisible(true)]
internal sealed class AmpleNumberFormat() : AmpleFormat(AmplePalette.Number, "AMPLE number");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Keyword)] [Name("AMPLE keyword")] [UserVisible(true)]
internal sealed class AmpleKeywordFormat() : AmpleFormat(AmplePalette.Keyword, "AMPLE keyword");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Directive)] [Name("AMPLE directive")] [UserVisible(true)]
internal sealed class AmpleDirectiveFormat() : AmpleFormat(AmplePalette.Directive, "AMPLE directive");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.BlockType)] [Name("AMPLE block type")] [UserVisible(true)]
internal sealed class AmpleBlockTypeFormat() : AmpleFormat(AmplePalette.BlockType, "AMPLE block type");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Declaration)] [Name("AMPLE block name")] [UserVisible(true)]
internal sealed class AmpleDeclarationFormat() : AmpleFormat(AmplePalette.Declaration, "AMPLE block name");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Reference)] [Name("AMPLE reference")] [UserVisible(true)]
internal sealed class AmpleReferenceFormat() : AmpleFormat(AmplePalette.Reference, "AMPLE reference");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Property)] [Name("AMPLE parameter")] [UserVisible(true)]
internal sealed class AmplePropertyFormat() : AmpleFormat(AmplePalette.Property, "AMPLE parameter");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Operator)] [Name("AMPLE operator")] [UserVisible(true)]
internal sealed class AmpleOperatorFormat() : AmpleFormat(AmplePalette.Operator, "AMPLE operator");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Punctuation)] [Name("AMPLE punctuation")] [UserVisible(true)]
internal sealed class AmplePunctuationFormat() : AmpleFormat(AmplePalette.Punctuation, "AMPLE punctuation");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Version)] [Name("AMPLE version")] [UserVisible(true)]
internal sealed class AmpleVersionFormat() : AmpleFormat(AmplePalette.Version, "AMPLE version");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Unit)] [Name("AMPLE unit")] [UserVisible(true)]
internal sealed class AmpleUnitFormat() : AmpleFormat(AmplePalette.Unit, "AMPLE unit");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Control)] [Name("AMPLE control word")] [UserVisible(true)]
internal sealed class AmpleControlFormat() : AmpleFormat(AmplePalette.Control, "AMPLE control word");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Function)] [Name("AMPLE built-in function")] [UserVisible(true)]
internal sealed class AmpleFunctionFormat() : AmpleFormat(AmplePalette.Function, "AMPLE built-in function");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Helper)] [Name("AMPLE helper")] [UserVisible(true)]
internal sealed class AmpleHelperFormat() : AmpleFormat(AmplePalette.Helper, "AMPLE helper");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.HelperDeclaration)] [Name("AMPLE helper declaration")] [UserVisible(true)]
internal sealed class AmpleHelperDeclarationFormat() : AmpleFormat(AmplePalette.HelperDeclaration, "AMPLE helper declaration");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Variable)] [Name("AMPLE variable declaration")] [UserVisible(true)]
internal sealed class AmpleVariableFormat() : AmpleFormat(AmplePalette.Variable, "AMPLE variable declaration");

[Export(typeof(EditorFormatDefinition))] [ClassificationType(ClassificationTypeNames = AmplePalette.Constant)] [Name("AMPLE note name or constant")] [UserVisible(true)]
internal sealed class AmpleConstantFormat() : AmpleFormat(AmplePalette.Constant, "AMPLE note name or constant");
