using System.IO;
using System.Text;

namespace CamelotView.Tests;

/// <summary>
/// What of LibVLC travels with the program: the folder copied next to the build, which is the
/// same one that ends up in the released package (the plugin list is in the project file of
/// the application). Every LibVLC plugin carries the text of its own license: the tests read it
/// there, in the files, so a plugin added to the list by mistake is found by what it declares
/// and not by its name.
/// </summary>
public class LibVlcPackageTests
{
    private const string LicensePrefix = "Licensed under the terms of the GNU ";
    private const string Lgpl = LicensePrefix + "Lesser General Public License, version 2.1 or later";
    private const string Gpl = LicensePrefix + "General Public License";

    private static string LibVlcDir => Path.Combine(AppContext.BaseDirectory, "libvlc");

    private static List<string> Plugins() =>
        Directory.EnumerateFiles(Path.Combine(LibVlcDir, "win-x64", "plugins"), "*.dll", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToList();

    private static string Name(string path) => Path.GetRelativePath(LibVlcDir, path).Replace('\\', '/');

    [Fact]
    public void Only_the_64_bit_LibVLC_is_copied()
    {
        var architectures = Directory.EnumerateDirectories(LibVlcDir).Select(Path.GetFileName).ToList();

        Assert.Equal(["win-x64"], architectures);
    }

    [Fact]
    public void Every_plugin_copied_states_the_LGPL()
    {
        var plugins = Plugins();
        Assert.NotEmpty(plugins);

        var others = new List<string>();
        foreach (var path in plugins)
        {
            var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            if (text.Contains(Gpl, StringComparison.Ordinal) || !text.Contains(Lgpl, StringComparison.Ordinal))
                others.Add(Name(path));
        }

        Assert.True(others.Count == 0,
            "These LibVLC plugins do not state the LGPL: they must not be in the list of the project file "
            + "(if the build folder is an old one, delete its \"libvlc\" folder and build again): "
            + string.Join(", ", others));
    }

    /// <summary>
    /// The plugins without which the program does nothing: if the list in the project file loses
    /// one of them, the build still succeeds and the video simply does not start.
    /// </summary>
    [Theory]
    [InlineData("access/liblive555_plugin.dll")]        // RTSP
    [InlineData("access/libaccess_imem_plugin.dll")]    // the recording fed by the app (fast playback)
    [InlineData("demux/libts_plugin.dll")]
    [InlineData("packetizer/libpacketizer_h264_plugin.dll")]
    [InlineData("codec/libavcodec_plugin.dll")]
    [InlineData("codec/libd3d11va_plugin.dll")]         // decoding on the graphics card
    [InlineData("video_output/libdirect3d11_plugin.dll")]
    [InlineData("video_output/libvmem_plugin.dll")]     // frames in memory
    [InlineData("codec/libpng_plugin.dll")]             // snapshots
    [InlineData("stream_out/libstream_out_standard_plugin.dll")] // exports
    [InlineData("mux/libmux_mp4_plugin.dll")]
    [InlineData("mux/libmux_ts_plugin.dll")]
    [InlineData("access_output/libaccess_output_file_plugin.dll")]
    [InlineData("audio_output/libmmdevice_plugin.dll")]
    public void The_plugins_the_program_cannot_do_without_are_copied(string plugin)
    {
        Assert.True(File.Exists(Path.Combine(LibVlcDir, "win-x64", "plugins", plugin)), plugin + " is missing");
    }
}
