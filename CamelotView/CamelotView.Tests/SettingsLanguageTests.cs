using System.Text.Json;
using System.Windows.Controls;
using CamelotView.Controls;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The interface language in Settings: the choices offered, the round trip through
/// <see cref="SettingsViewModel.Load"/> and <see cref="SettingsViewModel.SaveTo"/>, an unknown value
/// in the file, "Cancel", and the combo box of the real page bound to the model.
/// </summary>
public class SettingsLanguageTests
{
    private static string Json(AppConfig config) => JsonSerializer.Serialize(config);

    private static SettingsViewModel Loaded(string? language, out AppConfig config)
    {
        config = FakeSettingsEffects.Config();
        config.Language = language;
        var model = new FakeSettingsEffects().Model();
        model.Load(config);
        return model;
    }

    private static LanguageOption Option(SettingsViewModel model, string? code) => model.Languages.Single(o => o.Code == code);

    [Fact]
    public void The_choices_are_same_as_Windows_and_each_language_in_its_own_language()
    {
        var model = new FakeSettingsEffects().Model();

        Assert.Equal([null, .. AppLanguage.Supported], model.Languages.Select(o => o.Code));
        Assert.Equal("Same as Windows", model.Languages[0].Name);          // the tests run in English
        Assert.Equal("English", Option(model, "en").Name);
        Assert.Equal("Italiano", Option(model, "it").Name);
        Assert.Equal("Italiano", Option(model, "it").ToString());         // what the combo box shows

        // In Italian only the first choice changes: each language keeps its own name
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = TestCulture.Italian;   // only this thread
            var italian = new FakeSettingsEffects().Model();
            Assert.Equal(["Come Windows", "English", "Italiano"], italian.Languages.Select(o => o.Name));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("it")]
    [InlineData("en")]
    public void A_language_is_loaded_and_saved_back_unchanged(string? language)
    {
        var model = Loaded(language, out var config);
        var before = Json(config);

        Assert.Equal(language, model.SelectedLanguage?.Code);
        Assert.False(model.SaveTo(config));
        Assert.Equal(before, Json(config));
    }

    [Theory]
    [InlineData(null, "it")]
    [InlineData(null, "en")]
    [InlineData("it", "en")]
    [InlineData("en", "it")]
    [InlineData("it", null)]
    [InlineData("en", null)]
    public void A_chosen_language_reaches_the_configuration_only_with_Save(string? from, string? to)
    {
        var model = Loaded(from, out var config);
        var expected = FakeSettingsEffects.Config();
        expected.Language = to;

        model.SelectedLanguage = Option(model, to);
        Assert.Equal(from, config.Language);                                // not before saving

        Assert.False(model.SaveTo(config));                                 // not a recorder change
        Assert.Equal(Json(expected), Json(config));                         // only that field changed
    }

    [Theory]
    [InlineData("xx")]
    [InlineData("auto")]
    [InlineData("")]
    public void An_unknown_value_shows_as_same_as_Windows_and_stays_in_the_file_until_changed(string language)
    {
        var model = Loaded(language, out var config);

        Assert.Null(model.SelectedLanguage?.Code);
        model.SaveTo(config);
        Assert.Equal(language, config.Language);                            // same meaning: left as it was

        model.SelectedLanguage = Option(model, "en");
        model.SaveTo(config);
        Assert.Equal("en", config.Language);
    }

    [Fact]
    public void A_known_language_written_differently_is_recognized()
    {
        var model = Loaded(" IT ", out var config);

        Assert.Equal("it", model.SelectedLanguage?.Code);
        model.SaveTo(config);
        Assert.Equal(" IT ", config.Language);                              // unchanged choice, untouched value
    }

    [Fact]
    public void Cancel_leaves_the_configuration_untouched()
    {
        var model = Loaded("it", out var config);
        var before = Json(config);
        var closed = new List<SettingsCloseEventArgs>();
        model.CloseRequested += (_, e) => closed.Add(e);

        model.SelectedLanguage = Option(model, "en");
        model.CancelCommand.Execute(null);

        Assert.False(Assert.Single(closed).Save);
        Assert.Equal(before, Json(config));

        // Reopened, the page shows the saved language again
        model.Load(config);
        Assert.Equal("it", model.SelectedLanguage?.Code);
    }

    [Fact]
    public void No_selection_counts_as_same_as_Windows()
    {
        var model = Loaded("en", out var config);

        model.SelectedLanguage = null;
        model.SaveTo(config);

        Assert.Null(config.Language);
    }
}

/// <summary>The language combo box of the real Settings page, bound to its model (no window on screen).</summary>
[Collection(BindingErrorTests.WpfApplication)]
public class SettingsLanguageBindingTests
{
    [Fact]
    public void The_language_combo_box_shows_the_configured_language_and_writes_the_choice() => UiThread.RunSta(() =>
    {
        BindingErrorTests.UseTheme();
        var config = FakeSettingsEffects.Config();
        config.Language = "en";
        SettingsPanel? view = null;

        var errors = BindingErrorTests.CollectBindingErrors(() =>
        {
            view = new SettingsPanel();
            view.LoadSettings(config);
            BindingErrorTests.Named<TabControl>(view, "SettingsTabs").SelectedItem = BindingErrorTests.Named<TabItem>(view, "StartupTab");
            view.Measure(new System.Windows.Size(1600, 2000));
            view.Arrange(new System.Windows.Rect(0, 0, 1600, 2000));
            view.UpdateLayout();
        });

        Assert.Empty(errors);
        var combo = BindingErrorTests.Named<ComboBox>(view!, "LanguageCombo");
        Assert.Equal(3, combo.Items.Count);
        Assert.Equal("en", Assert.IsType<LanguageOption>(combo.SelectedItem).Code);

        combo.SelectedIndex = combo.Items.Cast<LanguageOption>().ToList().FindIndex(o => o.Code == "it");
        view!.SaveToConfig(config);
        Assert.Equal("it", config.Language);

        combo.SelectedIndex = 0;
        view.SaveToConfig(config);
        Assert.Null(config.Language);
    });
}
