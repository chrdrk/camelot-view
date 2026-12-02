using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// Texts with a count agree with it in both languages (<see cref="TextLookup.Plural"/>): one
/// form for 1, the other for every other count, zero included. One text of each kind: a whole
/// sentence with a single count, a count with its noun inside a sentence, two independent
/// counts, and the stream counter of the status bar (a ratio, which follows the total).
/// </summary>
public class PluralTextTests
{
    private static T InLanguage<T>(CultureInfo culture, Func<T> read)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            // Only this thread: the other tests keep running in English
            CultureInfo.CurrentUICulture = culture;
            return read();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static string English(Func<string> read) => InLanguage(TestCulture.English, read);

    private static string Italian(Func<string> read) => InLanguage(TestCulture.Italian, read);

    [Theory]
    [InlineData(0, "many")]
    [InlineData(1, "one")]
    [InlineData(2, "many")]
    [InlineData(21, "many")]
    [InlineData(-1, "many")]
    public void Plural_takes_the_first_form_only_for_one(int count, string expected)
    {
        Assert.Equal(expected, TextLookup.Plural(count, "one", "many"));
    }

    [Fact]
    public void FormatCount_puts_the_count_in_the_form_that_agrees_with_it()
    {
        Assert.Equal("1 camera", TextLookup.FormatCount(1, "{0} camera", "{0} cameras"));
        Assert.Equal("0 cameras", TextLookup.FormatCount(0, "{0} camera", "{0} cameras"));
    }

    [Theory]
    [InlineData(0, "0 cameras do not count in this verdict", "0 telecamere non contano in questo giudizio")]
    [InlineData(1, "1 camera does not count in this verdict", "1 telecamera non conta in questo giudizio")]
    [InlineData(2, "2 cameras do not count in this verdict", "2 telecamere non contano in questo giudizio")]
    public void A_sentence_with_one_count(int count, string english, string italian)
    {
        string Read() => TextLookup.FormatCount(count, PerformanceText.ExcludedOne, PerformanceText.ExcludedMany);

        Assert.StartsWith(english, English(Read), StringComparison.Ordinal);
        Assert.StartsWith(italian, Italian(Read), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "0 channels", "0 canali")]
    [InlineData(1, "1 channel", "1 canale")]
    [InlineData(2, "2 channels", "2 canali")]
    public void A_count_with_its_noun(int channels, string english, string italian)
    {
        Assert.Equal(english, English(() => DeviceSummary.ChannelsRead(channels, 0)));
        Assert.Equal(italian, Italian(() => DeviceSummary.ChannelsRead(channels, 0)));
    }

    [Theory]
    [InlineData(1, "1 bay, no disk present", "1 alloggiamento, nessun disco presente")]
    [InlineData(2, "2 bays, no disk present", "2 alloggiamenti, nessun disco presente")]
    public void A_count_with_its_noun_inside_a_sentence(int bays, string english, string italian)
    {
        var disks = Enumerable.Range(0, bays).Select(_ => new DiskInfo { Present = false }).ToList();

        Assert.Equal(english, English(() => DeviceSummary.DisksStatus(disks)));
        Assert.Equal(italian, Italian(() => DeviceSummary.DisksStatus(disks)));
    }

    [Theory]
    [InlineData(0, 2, "0 channels read, 2 not available", "0 canali letti, 2 non disponibili")]
    [InlineData(1, 1, "1 channel read, 1 not available", "1 canale letto, 1 non disponibile")]
    [InlineData(2, 0, "2 channels", "2 canali")]
    [InlineData(2, 1, "2 channels read, 1 not available", "2 canali letti, 1 non disponibile")]
    [InlineData(1, 2, "1 channel read, 2 not available", "1 canale letto, 2 non disponibili")]
    public void Two_independent_counts(int read, int failed, string english, string italian)
    {
        Assert.Equal(english, English(() => DeviceSummary.ChannelsRead(read + failed, failed)));
        Assert.Equal(italian, Italian(() => DeviceSummary.ChannelsRead(read + failed, failed)));
    }

    [Fact]
    public void The_alarm_inputs_and_outputs_agree_each_with_its_count()
    {
        Assert.Equal("0 inputs, 1 output", English(() => DeviceSummary.AlarmInputsOutputs(0, 1)));
        Assert.Equal("1 ingresso, 2 uscite", Italian(() => DeviceSummary.AlarmInputsOutputs(1, 2)));
    }

    [Theory]
    [InlineData(1, 0, "0/1 stream", "0/1 stream")]
    [InlineData(1, 1, "1/1 stream", "1/1 stream")]
    [InlineData(2, 1, "1/2 streams", "1/2 stream")]
    public void The_stream_counter_follows_the_streams_on_screen(int shown, int connected, string english, string italian)
    {
        string Read()
        {
            var config = new AppConfig { Cameras = [new CameraConfig { Channel = 1 }, new CameraConfig { Channel = 2 }] };
            config.Nvr.Ip = "192.0.2.10";
            var status = new StatusBarViewModel(config);
            for (int ch = 1; ch <= connected; ch++) status.SetStreamStatus(ch, CameraStatus.Connected);
            status.Refresh(Enumerable.Range(1, shown).ToList(), liveVisible: true);
            return status.ConnectionText;
        }

        Assert.EndsWith(" · " + english, English(Read), StringComparison.Ordinal);
        Assert.EndsWith(" · " + italian, Italian(Read), StringComparison.Ordinal);
    }
}
