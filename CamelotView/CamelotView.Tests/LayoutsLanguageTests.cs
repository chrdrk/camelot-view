using System.Globalization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The names of the built-in layouts, of the layout kinds and of the shapes are read when they
/// are shown, in the language in force: the catalogs built at type initialization do not keep
/// the language of the first reader. Layout keys and shape identifiers stay the same in every
/// language.
/// </summary>
public class LayoutsLanguageTests
{
    private static T InItalian<T>(Func<T> read)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            // Only this thread: the other tests keep running in English
            CultureInfo.CurrentUICulture = TestCulture.Italian;
            return read();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Built_in_layouts_and_kinds_are_named_in_the_language_in_force_with_the_same_keys()
    {
        var config = LayoutCatalogTests.Config();
        var english = LayoutCatalog.All(config);

        var italian = InItalian(() => LayoutCatalog.All(config));

        Assert.Equal(["Grid", "Two rows", "Main + others", "Single"], english.Take(4).Select(e => e.Name));
        Assert.Equal(["Griglia", "Due file", "Principale + altre", "Singola"], italian.Take(4).Select(e => e.Name));
        Assert.Equal(["Built-in", "Custom", "Named"], english.Select(e => e.KindText).Distinct());
        Assert.Equal(["Automatica", "Personalizzata", "Fotografia"], InItalian(() => italian.Select(e => e.KindText).Distinct().ToList()));
        Assert.Equal(italian.Select(e => e.Key), english.Select(e => e.Key));
        Assert.Equal(italian.Select(e => e.ButtonId), english.Select(e => e.ButtonId));
        // Names typed by the user are data: the same in every language
        Assert.Equal(italian.Skip(4).Select(e => e.Name), english.Skip(4).Select(e => e.Name));
    }

    [Fact]
    public void Shapes_are_named_in_the_language_in_force_with_the_same_identifiers()
    {
        var english = LayoutShapes.All.Select(s => (s.Id, s.Name)).ToList();

        var italian = InItalian(() => LayoutShapes.All.Select(s => (s.Id, s.Name)).ToList());

        Assert.Equal(italian.Select(s => s.Id), english.Select(s => s.Id));
        Assert.Equal("1 grande + 5", italian.Single(s => s.Id == "1+5").Name);
        Assert.Equal("1 large + 5", english.Single(s => s.Id == "1+5").Name);
        Assert.Equal("Wide: 3×4", english.Single(s => s.Id == "3x4").Name);
        Assert.Equal("2×2", english.Single(s => s.Id == "2x2").Name);
        Assert.Equal(english.Count, english.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void A_computed_built_in_layout_is_named_in_the_language_in_force()
    {
        var cameras = Enumerable.Range(1, 4).Select(i => new CameraConfig { Channel = i, Enabled = true, Position = i - 1 }).ToList();

        Assert.Equal("Two rows", LayoutDefinition.CreateWide(cameras).Name);
        Assert.Equal("Wide", InItalian(() => LayoutDefinition.CreateWide(cameras).Name));
        Assert.Equal("1 large + 5", LayoutDefinition.FromShape(LayoutShapes.Find("1+5")!, [1, 2]).Name);
        Assert.Equal("1 grande + 5", InItalian(() => LayoutDefinition.FromShape(LayoutShapes.Find("1+5")!, [1, 2]).Name));
    }

    [Fact]
    public void The_empty_slot_choice_is_the_same_value_at_every_read()
    {
        Assert.Equal(CameraChoice.Empty, CameraChoice.Empty);
        Assert.Equal("— empty —", CameraChoice.Empty.ToString());
        Assert.Equal("— vuoto —", InItalian(() => CameraChoice.Empty.ToString()));
    }
}
