using System.Text;
using PdfEngine;
using PdfEngine.Annotations;
using PdfEngine.Editing;
using PdfEngine.Organize;
using Xunit;

namespace PdfEngine.Tests;

/// <summary>
/// Pages with two fonts of the same name and different codes (make_same_name_fonts_pdf.py, like the files macOS writes):
/// PDFium used to write all their lines with the first font, making unreadable also the lines nobody touched.
/// </summary>
public class SameNameFontsTests
{
    private const string Plain = "same-name-subsets.pdf", InObjectStream = "same-name-subsets-objstm.pdf", NoTag = "same-name-no-tag.pdf";
    private static readonly string[] Original = { "Comune di prova", "Seconda riga", "nove province", "cena aridi sci" };

    private static string PathOf(string fixture) => Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture);

    private static string[] Texts(PdfDocument document)
    {
        using var page = document.GetPage(0);
        return PdfTextEditing.List(page).Select(l => l.Text.Trim()).ToArray();
    }

    private static byte[] Render(PdfDocument document)
    {
        using var page = document.GetPage(0);
        return page.RenderToBgra(595, 842);
    }

    private static void Edit(PdfDocument document, Action<PdfPage> edit)
    {
        using var page = document.GetPage(0);
        edit(page);
    }

    private static string[] With(int line, string text)
    {
        var expected = (string[])Original.Clone();
        expected[line] = text;
        return expected;
    }

    [Theory]
    [InlineData(Plain, 0, "Comune di provaa")]
    [InlineData(Plain, 1, "Seconda rigaa")]
    [InlineData(InObjectStream, 0, "Comune di provaa")]
    [InlineData(InObjectStream, 1, "Seconda rigaa")]
    public void Adding_a_letter_keeps_every_line_readable_in_its_own_font_also_after_saving(string fixture, int line, string text)
    {
        using var document = PdfDocument.OpenFromPath(PathOf(fixture));
        Assert.Equal(Original, Texts(document));
        Edit(document, page =>
        {
            var result = PdfTextEditing.Replace(page, line, text);
            Assert.False(result.UsedFallbackFont);
            result.Undo.Dispose();
        });

        Assert.Equal(With(line, text), Texts(document));
        using var reopened = PdfDocument.OpenFromBytes(document.SaveToBytes());
        Assert.Equal(With(line, text), Texts(reopened));
    }

    [Theory]
    [InlineData(Plain)]
    [InlineData(InObjectStream)]
    public void Moving_adding_and_deleting_leave_the_other_lines_alone(string fixture)
    {
        using var document = PdfDocument.OpenFromPath(PathOf(fixture));
        var before = Render(document);
        Edit(document, page => PdfTextEditing.Move(page, 1, 0, 0).Dispose());
        Assert.Equal(before, Render(document));

        Edit(document, page => PdfTextEditing.Insert(page, 72, 500, "Nuova", 12, new PdfColor(0, 0, 0)).Undo.Dispose());
        Assert.Equal(Original.Append("Nuova"), Texts(document));

        Edit(document, page => PdfTextEditing.Remove(page, 0).Dispose());
        using var reopened = PdfDocument.OpenFromBytes(document.SaveToBytes());
        Assert.Equal(Original.Skip(1).Append("Nuova"), Texts(reopened));
    }

    [Fact]
    public void Undo_gives_the_page_back_exactly()
    {
        using var document = PdfDocument.OpenFromPath(PathOf(Plain));
        var before = Render(document);
        PdfEditRecord? record = null;
        Edit(document, page => record = PdfTextEditing.Replace(page, 1, "Seconda rigaa").Undo);
        Assert.NotEqual(before, Render(document));
        Edit(document, page => record!.Undo(page));
        Assert.Equal(before, Render(document));
        record!.Dispose();
    }

    [Fact]
    public void A_character_whose_code_belongs_to_another_letter_is_not_drawn_as_that_letter()
    {
        // The subset has no "!"; its usual code, 0x21, is "C" here.
        using var document = PdfDocument.OpenFromPath(PathOf(Plain));
        Edit(document, page =>
        {
            var result = PdfTextEditing.Replace(page, 0, "Comune di prova!");
            Assert.True(result.UsedFallbackFont);
            result.Undo.Dispose();
        });

        Assert.Equal(With(0, "Comune di prova!"), Texts(document));
    }

    [Fact]
    public void Saved_files_have_the_real_font_names_and_the_callers_bytes_are_not_touched()
    {
        var bytes = File.ReadAllBytes(PathOf(Plain));
        var untouched = (byte[])bytes.Clone();
        using var document = PdfDocument.OpenFromBytes(bytes);
        Assert.Equal(untouched, bytes);
        using (var page = document.GetPage(0))
        {
            Assert.All(PdfTextEditing.List(page), l => Assert.Equal("PDF26Sans", l.FontName));
        }

        AssertRealNames(document.SaveToBytes());
    }

    [Fact]
    public void Merged_files_have_the_real_font_names()
    {
        var output = Path.Combine(Path.GetTempPath(), $"yumi-merge-{Guid.NewGuid():N}.pdf");
        try
        {
            PdfMergeSplitService.Merge(new[] { PathOf(Plain), PathOf(InObjectStream) }, output);
            AssertRealNames(File.ReadAllBytes(output));
        }
        finally
        {
            File.Delete(output);
        }
    }

    private static void AssertRealNames(byte[] saved)
    {
        var text = Encoding.Latin1.GetString(saved);
        Assert.Contains("ABCDEF+PDF26Sans", text);
        Assert.Contains("GHIJKL+PDF26Sans", text);
        Assert.DoesNotContain("ABCDEF~", text);
        Assert.DoesNotContain("GHIJKL~", text);
    }

    [Fact]
    public void A_page_that_cannot_be_rewritten_safely_is_refused_and_left_as_it_was()
    {
        using var document = PdfDocument.OpenFromPath(PathOf(NoTag));
        var before = Render(document);
        Edit(document, page =>
        {
            Assert.Throws<PdfException>(() => PdfTextEditing.Replace(page, 1, "Seconda rigaa"));
            Assert.Throws<PdfException>(() => PdfTextEditing.Move(page, 1, 5, 5));
            Assert.Throws<PdfException>(() => PdfTextEditing.Remove(page, 1));
            Assert.Throws<PdfException>(() => PdfTextEditing.Insert(page, 72, 500, "Nuova", 12, new PdfColor(0, 0, 0)));
        });

        Assert.Equal(before, Render(document));
        using var reopened = PdfDocument.OpenFromBytes(document.SaveToBytes());
        Assert.Equal(Original, Texts(reopened));
    }

    [Fact]
    public void A_file_without_confusable_fonts_is_opened_as_it_is()
    {
        var bytes = File.ReadAllBytes(PathOf("subset-font.pdf"));
        Assert.Same(bytes, SubsetFontAliases.Apply(bytes, out var changed));
        Assert.False(changed);
        Assert.False(SubsetFontAliases.HasConfusableFontsInObjectStreams(bytes));
    }
}
