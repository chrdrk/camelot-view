using System.IO;

namespace CamelotView.Services;

/// <summary>
/// The fixed folder for what the program saves on request (CSV list and clips of
/// Recordings, snapshots), given at startup with "--output-dir &lt;folder&gt;". With the fixed
/// folder the files go there with the default name, without the "Save as" window and without a copy
/// to the clipboard: it serves the tests and whoever uses the program as a kiosk. Without it, everything as usual.
/// </summary>
public static class OutputFolder
{
    /// <summary>The fixed folder, or null if it was not given.</summary>
    public static string? Fixed { get; private set; }

    /// <summary>Uses the given folder for this run (null: no fixed folder).</summary>
    public static void Use(string? folder) => Fixed = folder == null ? null : Path.GetFullPath(folder);

    /// <summary>
    /// The path of a file with the given name in the fixed folder, creating the folder if it is missing;
    /// null if there is no fixed folder (the caller asks the user where to save).
    /// </summary>
    public static string? PathFor(string fileName)
    {
        if (Fixed == null) return null;
        Directory.CreateDirectory(Fixed);
        return Path.Combine(Fixed, fileName);
    }
}
