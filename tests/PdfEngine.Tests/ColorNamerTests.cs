using PdfEngine.Viewing;
using Xunit;

namespace PdfEngine.Tests;

public class ColorNamerTests
{
    [Fact]
    public void EveryPaletteColor_IsNamedItselfAndExact()
    {
        foreach (var (name, r, g, b) in ColorNamer.Entries)
        {
            var found = ColorNamer.Describe(r, g, b);
            Assert.Equal(name, found.Name);
            Assert.True(found.IsExact, name);
            Assert.Equal(0, found.Distance, 6);
        }
    }

    [Fact]
    public void PaletteNames_AreUnique_AndNoTwoEntriesLookTheSame()
    {
        var entries = ColorNamer.Entries;
        Assert.Equal(entries.Count, entries.Select(e => e.Name).Distinct().Count());

        // Two entries closer than the "exact" threshold could not be told apart by the detector.
        for (var i = 0; i < entries.Count; i++)
        {
            for (var j = i + 1; j < entries.Count; j++)
            {
                var a = ColorNamer.ToLab(entries[i].R, entries[i].G, entries[i].B);
                var b = ColorNamer.ToLab(entries[j].R, entries[j].G, entries[j].B);
                var d = Math.Sqrt(Math.Pow(a.L - b.L, 2) + Math.Pow(a.A - b.A, 2) + Math.Pow(a.B - b.B, 2));
                Assert.True(d > 2 * ColorNamer.ExactThreshold, $"{entries[i].Name} and {entries[j].Name} are {d:0.0} apart");
            }
        }
    }

    [Theory]
    [InlineData(250, 20, 20, "Rosso")]
    [InlineData(10, 10, 12, "Nero")]
    [InlineData(250, 250, 250, "Bianco")]
    [InlineData(120, 120, 124, "Grigio")]
    [InlineData(255, 140, 0, "Arancione")]
    [InlineData(20, 200, 40, "Verde brillante")]
    [InlineData(0, 90, 0, "Verde scuro")]
    [InlineData(135, 206, 250, "Celeste")]
    [InlineData(255, 250, 80, "Giallo")]
    [InlineData(200, 100, 100, "Rosa antico")]
    [InlineData(38, 131, 219, "Blu medio")]
    [InlineData(0, 120, 255, "Azzurro")]
    public void NearbyColors_GetTheirEverydayName(int r, int g, int b, string expected)
    {
        var found = ColorNamer.Describe((byte)r, (byte)g, (byte)b);
        Assert.Equal(expected, found.Name);
    }

    // The colours of "Verifica_Pendenze_Comune_di_Paradiso003.pdf" (a report with pastel table rows), which the detector used to name
    // wrongly: the very light greys as "Bianco", the pale green as "Beige", the pale turquoise as a grey.
    [Theory]
    [InlineData(243, 243, 243, "Grigio molto chiaro")]
    [InlineData(238, 238, 238, "Grigio molto chiaro")]
    [InlineData(119, 119, 119, "Grigio")]
    [InlineData(85, 85, 85, "Grigio scuro")]
    [InlineData(217, 234, 211, "Verde pallido")]
    [InlineData(182, 215, 168, "Verde pastello")]
    [InlineData(207, 226, 243, "Azzurro pallido")]
    [InlineData(220, 230, 245, "Azzurro pallido")]
    [InlineData(205, 239, 234, "Turchese pallido")]
    [InlineData(208, 238, 240, "Turchese pallido")]
    [InlineData(244, 204, 204, "Rosa pastello")]
    [InlineData(227, 212, 240, "Lilla pallido")]
    [InlineData(255, 242, 204, "Crema")]
    [InlineData(252, 224, 200, "Pesca")]
    public void PastelDocumentColors_AreNamedByTheirTint(int r, int g, int b, string expected)
    {
        Assert.Equal(expected, ColorNamer.Describe((byte)r, (byte)g, (byte)b).Name);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(70)]
    [InlineData(128)]
    [InlineData(200)]
    [InlineData(240)]
    [InlineData(254)]
    [InlineData(255)]
    public void EveryGrey_IsNamedAsAGrey_NeverByAColour(int v)
    {
        var found = ColorNamer.Describe((byte)v, (byte)v, (byte)v);
        Assert.True(found.Name is "Nero" or "Bianco" || found.Name.StartsWith("Grigio"), found.Name);
        Assert.True(found.IsExact);
    }

    [Fact]
    public void Greys_GetLighterNamesAsTheyGetLighter()
    {
        var order = new[] { "Nero", "Grigio molto scuro", "Grigio scuro", "Grigio", "Grigio chiaro", "Grigio molto chiaro", "Bianco" };
        var last = -1;
        for (var v = 0; v <= 255; v++)
        {
            var index = Array.IndexOf(order, ColorNamer.Describe((byte)v, (byte)v, (byte)v).Name);
            Assert.True(index >= last, $"grey {v} went back from band {last} to {index}");
            last = index;
        }

        Assert.Equal(order.Length - 1, last);
    }

    [Fact]
    public void AColorBetweenNames_IsNotExact_ButStillNamed()
    {
        var found = ColorNamer.Describe(120, 170, 90);
        Assert.False(found.IsExact);
        Assert.False(string.IsNullOrEmpty(found.Name));
        Assert.True(found.Distance > ColorNamer.ExactThreshold);
    }

    [Fact]
    public void LabConversion_HasTheKnownEndPoints()
    {
        var white = ColorNamer.ToLab(255, 255, 255);
        Assert.Equal(100, white.L, 1);
        Assert.Equal(0, white.A, 1);
        Assert.Equal(0, white.B, 1);

        var black = ColorNamer.ToLab(0, 0, 0);
        Assert.Equal(0, black.L, 3);

        var red = ColorNamer.ToLab(255, 0, 0);
        Assert.Equal(53.2, red.L, 0);
        Assert.Equal(80.1, red.A, 0);
    }
}
