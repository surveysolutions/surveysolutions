using System.Linq;
using System.Runtime.CompilerServices;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Fields;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.PdfInterview;

namespace WB.Tests.Unit.BoundedContexts.Headquarters.PdfInterview;

[TestOf(typeof(PdfRtlText))]
public class PdfRtlTextTests
{
    [TestCase("أسئلة غير مجابة", "أسئلة غير مجابة")]
    [TestCase("33 أقسام", "أقسام 33")]
    [TestCase("557 أسئلة غير مجابة", "أسئلة غير مجابة 557")]
    [TestCase("مفتاح المقابلة: 03-48-65-67", "03-48-65-67 :مفتاح المقابلة")]
    [TestCase("تم إنشاؤه بواسطة http://localhost:5001/primary", "http://localhost:5001/primary تم إنشاؤه بواسطة")]
    [TestCase("في 2026-11-17 20:21 +00:00", "2026-11-17 20:21 +00:00 في")]
    [TestCase("(تعيين #939)", "(939# تعيين)")]
    public void when_reordering_right_to_left_line_should_reverse_directional_runs(string logical, string visual)
    {
        Assert.That(PdfRtlText.ToVisualOrder(logical), Is.EqualTo(visual));
    }

    [TestCase("مفتاح 1", true)]
    [TestCase("12 مفتاح", true)]
    [TestCase("Interview مفتاح", false)]
    [TestCase("، Interview مفتاح", false)]
    [TestCase("2026-11-17", false)]
    public void when_detecting_line_direction_should_use_first_letter(string text, bool isRightToLeft)
    {
        Assert.That(PdfRtlText.StartsRightToLeft(text), Is.EqualTo(isRightToLeft));
    }

    [Test]
    public void when_right_to_left_run_has_parts_with_different_formatting_should_reverse_parts()
    {
        var pieces = new[] { ("حجم ", "title"), ("المقابلة", "bold") };

        var visual = PdfRtlText.ToVisualOrder(pieces);

        Assert.That(visual, Is.EqualTo(new[] { ("المقابلة", "bold"), (" حجم", "title") }));
    }

    [Test]
    public void when_reordering_chunks_with_same_formatting_should_merge_them_into_one_run()
    {
        var pieces = new[] { ("أسئلة مجا", "a"), ("بة", "a"), (" 12", "a") };

        var visual = PdfRtlText.ToVisualOrder(pieces);

        Assert.That(visual, Is.EqualTo(new[] { ("12 أسئلة مجابة", "a") }));
    }
}

[TestOf(typeof(ParagraphExtensions))]
public class ParagraphExtensionsRtlTests
{
    [Test]
    public void when_adding_wrapped_text_should_split_long_runs_in_logical_order()
    {
        var paragraph = new Document().AddSection().AddParagraph();
        var rtlText = string.Concat(Enumerable.Range(0, 30).Select(i => (char)('\u0621' + i)));

        paragraph.AddWrapFormattedText(new string('a', 30), PdfStyles.Default);
        paragraph.AddWrapFormattedText(rtlText, PdfStyles.Default);
        paragraph.AddWrapFormattedText("عربي abcdefghijklmnop", PdfStyles.Default);

        var texts = paragraph.Elements.OfType<FormattedText>()
            .Select(text => string.Concat(text.Elements.OfType<Text>().Select(t => t.Content))).ToArray();
        Assert.That(texts, Is.EqualTo(new[]
        {
            new string('a', 15),
            new string('a', 15),
            rtlText.Substring(0, 15),
            rtlText.Substring(15),
            "عربي",
            " ",
            "abcdefghijklmno",
            "p",
        }));
    }

    [Test]
    public void when_wrapping_mixed_text_should_not_split_short_words_at_chunk_boundaries()
    {
        var paragraph = new Document().AddSection().AddParagraph();
        paragraph.AddWrapFormattedText("نص عربي طويل Latin text", PdfStyles.Default);

        var texts = paragraph.Elements.OfType<FormattedText>()
            .Select(text => string.Concat(text.Elements.OfType<Text>().Select(t => t.Content))).ToArray();

        Assert.That(texts, Is.EqualTo(new[] { "نص", " ", "عربي", " ", "طويل", " ", "Latin", " ", "text" }));
    }

    [Test]
    public void when_adding_wrapped_text_should_preserve_explicit_line_breaks()
    {
        var paragraph = new Document().AddSection().AddParagraph();
        paragraph.AddWrappedText("first\n\nthird");

        Assert.That(GetLines(paragraph), Is.EqualTo(new[] { "first", "", "third" }));
    }

    private static string[] GetLines(Paragraph paragraph)
    {
        var lines = new[] { "" }.ToList();
        foreach (var element in paragraph.Elements)
        {
            if (element is Character { SymbolName: SymbolName.LineBreak })
                lines.Add("");
            else if (element is Text text)
                lines[^1] += text.Content;
            else if (element is FormattedText formattedText)
                lines[^1] += string.Concat(formattedText.Elements.OfType<Text>().Select(text => text.Content));
        }

        return lines.ToArray();
    }
}

[TestOf(typeof(PdfRtlLayout))]
public class PdfRtlLayoutTests
{
    [OneTimeSetUp]
    public void SetUpFonts() => RuntimeHelpers.RunClassConstructor(typeof(PdfInterviewGenerator).TypeHandle);

    [Test]
    public void when_applying_visual_order_should_reorder_short_lines_and_wrap_long_rtl_text()
    {
        var document = CreateDocument(out var section);
        var label = section.AddParagraph();
        label.AddWrapFormattedText("557 أسئلة غير مجابة", PdfStyles.QuestionAnswer);
        label.AddLineBreak();
        label.AddText("English line 1");

        var longLine = section.AddParagraph();
        var longLineText = string.Concat(Enumerable.Repeat("مقابلة", 200));
        longLine.AddWrapFormattedText(longLineText, PdfStyles.QuestionAnswer);

        var withField = section.AddParagraph();
        withField.AddText("صفحة 1 ");
        withField.AddPageField();

        PdfRtlLayout.ApplyVisualOrder(document);

        Assert.That(GetLines(label), Is.EqualTo(new[] { "أسئلة غير مجابة 557", "English line 1" }));
        Assert.That(label.Elements.OfType<FormattedText>().All(text => text.Style == PdfStyles.QuestionAnswer), Is.True);
        Assert.That(GetLines(longLine).Length, Is.GreaterThan(1));
        Assert.That(string.Concat(GetLines(longLine)), Is.EqualTo(longLineText));
        Assert.That(withField.Elements.OfType<PageField>().Count(), Is.EqualTo(1));
        Assert.That(GetLines(withField).Single(), Is.EqualTo("صفحة 1 "));
    }

    [Test]
    public void when_applying_visual_order_should_preserve_explicit_multiline_rtl_text()
    {
        var document = CreateDocument(out var section);
        var paragraph = section.AddParagraph();
        paragraph.AddWrapFormattedText("مرحبا 123\nالعالم 456", PdfStyles.QuestionAnswer);

        PdfRtlLayout.ApplyVisualOrder(document);

        Assert.That(GetLines(paragraph), Is.EqualTo(new[] { "123 مرحبا", "456 العالم" }));
    }

    [Test]
    public void when_applying_visual_order_should_reorder_text_within_tab_columns_and_preserve_tab_stops()
    {
        var document = CreateDocument(out var section);
        var paragraph = section.AddParagraph();
        paragraph.Format.AddTabStop(MigraDoc.DocumentObjectModel.Unit.FromPoint(70), TabAlignment.Left);
        paragraph.AddText("المساحة 2");
        paragraph.AddTab();
        paragraph.AddText("123 متر");

        PdfRtlLayout.ApplyVisualOrder(document);

        Assert.That(GetLines(paragraph), Is.EqualTo(new[] { "2 المساحة\tمتر 123" }));
        Assert.That(paragraph.Elements.OfType<Character>().Single().SymbolName, Is.EqualTo(SymbolName.Tab));
        Assert.That(paragraph.Format.TabStops[0].Position.Point, Is.EqualTo(70));
    }

    [Test]
    public void when_applying_visual_order_should_keep_bookmark_of_section_title()
    {
        var document = CreateDocument(out var section);
        var title = section.AddParagraph();
        title.AddBookmark("القسم 1");
        title.AddText("القسم 1");

        PdfRtlLayout.ApplyVisualOrder(document);

        Assert.That(title.Elements[0], Is.InstanceOf<BookmarkField>());
        Assert.That(GetLines(title).Single(), Is.EqualTo("1 القسم"));
    }

    [Test]
    public void when_applying_visual_order_should_reorder_text_between_tabs_and_keep_tabs()
    {
        var document = CreateDocument(out var section);
        var paragraph = section.AddParagraph();
        paragraph.Format.AddTabStop(70, TabAlignment.Left);
        paragraph.AddWrapFormattedText("الطول 2", PdfStyles.QuestionTitle);
        paragraph.AddTab();
        paragraph.AddWrapFormattedText("12.5", PdfStyles.QuestionAnswer);
        paragraph.AddWrapFormattedText(" متر", PdfStyles.QuestionTitle);
        paragraph.AddLineBreak();
        paragraph.AddWrapFormattedText(" ", PdfStyles.QuestionTitle);
        paragraph.AddTab();
        paragraph.AddWrapFormattedText("خط العرض", PdfStyles.QuestionTitle);
        paragraph.AddTab();
        paragraph.AddWrapFormattedText("خط الطول", PdfStyles.QuestionTitle);

        PdfRtlLayout.ApplyVisualOrder(document);

        Assert.That(GetLines(paragraph), Is.EqualTo(new[] { "2 الطول\tمتر 12.5", " \tخط العرض\tخط الطول" }));
        Assert.That(paragraph.Format.TabStops.Count, Is.EqualTo(1));
    }

    [Test]
    public void when_using_upright_font_should_reset_italic_only_for_right_to_left_text()
    {
        var document = CreateDocument(out var section);
        var paragraph = section.AddParagraph();
        var arabic = paragraph.AddFormattedText("لم تتم الإجابة", PdfStyles.QuestionNotAnswered);
        var english = paragraph.AddFormattedText("Not answered", PdfStyles.QuestionNotAnswered);
        var styled = section.AddParagraph();
        styled.Style = PdfStyles.CommentAuthor;
        styled.AddText("المشرف");

        PdfRtlLayout.UseUprightFontForRightToLeftText(document);

        Assert.That(arabic.Font.Italic, Is.False);
        Assert.That(english.Values.Font?.Values.Italic, Is.Null);
        Assert.That(styled.Format.Font.Italic, Is.False);
    }

    private static Document CreateDocument(out Section section)
    {
        var document = new Document();
        new DefinePdfStyles().Define(document, isRightToLeft: true);
        section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = 33;
        section.PageSetup.RightMargin = 37;
        return document;
    }

    private static string[] GetLines(Paragraph paragraph)
    {
        var lines = new[] { "" }.ToList();
        foreach (var element in paragraph.Elements)
        {
            switch (element)
            {
                case Character { SymbolName: SymbolName.LineBreak }:
                    lines.Add("");
                    break;
                case Character { SymbolName: SymbolName.Tab }:
                    lines[^1] += "\t";
                    break;
                case Text text:
                    lines[^1] += text.Content;
                    break;
                case FormattedText formattedText:
                    lines[^1] += string.Concat(formattedText.Elements.OfType<Text>().Select(text => text.Content));
                    break;
            }
        }

        return lines.ToArray();
    }
}
