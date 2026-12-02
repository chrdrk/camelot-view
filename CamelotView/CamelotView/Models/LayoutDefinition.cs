using CamelotView.Localization;

namespace CamelotView.Models;

/// <summary>
/// Available layout types
/// </summary>
public enum LayoutType
{
    Grid,       // near-square grid, dynamic size
    Wide,       // 2 horizontal rows, dynamic size
    Focus,      // 1 large (2x2) + up to 5 small
    Fullscreen  // a single camera on the whole screen
}

/// <summary>
/// Definition of a cell in the layout
/// </summary>
public class CellDefinition
{
    public int Row { get; set; }
    public int Column { get; set; }
    public int RowSpan { get; set; } = 1;
    public int ColumnSpan { get; set; } = 1;
    public int? CameraChannel { get; set; } // null = empty cell
    public int Position { get; set; } // position in the grid for drag&drop

    public CellDefinition(int row, int col, int? channel, int position, int rowSpan = 1, int colSpan = 1)
    {
        Row = row;
        Column = col;
        CameraChannel = channel;
        Position = position;
        RowSpan = rowSpan;
        ColumnSpan = colSpan;
    }
}

/// <summary>
/// Defines the structure of a layout
/// </summary>
public class LayoutDefinition
{
    public LayoutType Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Rows { get; set; }
    public int Columns { get; set; }
    public List<CellDefinition> Cells { get; set; } = new();

    /// <summary>
    /// The layout of a catalog shape with the given cameras, slot by slot: the
    /// channel <c>i</c> goes into slot <c>i</c>; a null value, or the slots past the list, stay
    /// empty cells.
    /// </summary>
    public static LayoutDefinition FromShape(LayoutShape shape, IReadOnlyList<int?> channels) => new()
    {
        Type = shape.Slots.Count == 1 ? LayoutType.Fullscreen : shape.LargeSlots > 0 ? LayoutType.Focus : LayoutType.Grid,
        Name = shape.Name,
        Rows = shape.Rows,
        Columns = shape.Columns,
        Cells = shape.Slots
            .Select((slot, i) => new CellDefinition(slot.Row, slot.Column, i < channels.Count ? channels[i] : null, i, slot.RowSpan, slot.ColumnSpan))
            .ToList()
    };

    /// <summary>
    /// Near-square grid layout: size computed from the number of enabled cameras.
    /// Example: 4 cams → 2x2, 9 cams → 3x3, 7 cams → 3x3 with 2 empty cells.
    /// </summary>
    public static LayoutDefinition CreateGrid(List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        int n = enabled.Count;

        // No enabled camera: empty 1x1 grid
        if (n == 0)
        {
            return new LayoutDefinition
            {
                Type = LayoutType.Grid,
                Name = LayoutsText.AutomaticGrid,
                Rows = 1,
                Columns = 1,
                Cells = new List<CellDefinition> { new(0, 0, null, 0) }
            };
        }

        int cols = (int)Math.Ceiling(Math.Sqrt(n));
        int rows = (int)Math.Ceiling((double)n / cols);

        var cells = new List<CellDefinition>();
        int pos = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int? channel = pos < n ? enabled[pos].Channel : null;
                cells.Add(new(r, c, channel, pos));
                pos++;
            }
        }

        return new LayoutDefinition
        {
            Type = LayoutType.Grid,
            Name = LayoutsText.AutomaticGrid,
            Rows = rows,
            Columns = cols,
            Cells = cells
        };
    }

    /// <summary>
    /// Horizontal layout on 2 rows: size computed from the number of enabled cameras.
    /// n &lt;= 3: 1 row x n columns; n > 3: 2 rows x ceil(n/2) columns.
    /// </summary>
    public static LayoutDefinition CreateWide(List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        int n = enabled.Count;

        // No enabled camera: empty 1x1 grid
        if (n == 0)
        {
            return new LayoutDefinition
            {
                Type = LayoutType.Wide,
                Name = LayoutsText.DefinitionWide,
                Rows = 1,
                Columns = 1,
                Cells = new List<CellDefinition> { new(0, 0, null, 0) }
            };
        }

        int rows, cols;
        if (n <= 3)
        {
            rows = 1;
            cols = n;
        }
        else
        {
            rows = 2;
            cols = (int)Math.Ceiling(n / 2.0);
        }

        var cells = new List<CellDefinition>();
        int pos = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int? channel = pos < n ? enabled[pos].Channel : null;
                cells.Add(new(r, c, channel, pos));
                pos++;
            }
        }

        return new LayoutDefinition
        {
            Type = LayoutType.Wide,
            Name = LayoutsText.DefinitionWide,
            Rows = rows,
            Columns = cols,
            Cells = cells
        };
    }

    /// <summary>
    /// Focus layout: 1 large camera (2x2) + up to 5 small.
    /// If focusChannel is not enabled the first enabled camera is used as a fallback.
    /// </summary>
    public static LayoutDefinition CreateFocus(int focusChannel = 1, List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        // Fallback: if focusChannel is not among the enabled ones, use the first enabled
        if (enabled.Count > 0 && !enabled.Any(c => c.Channel == focusChannel))
            focusChannel = enabled[0].Channel;

        // Satellites: enabled ones other than the focus, first 5
        var smallChannels = enabled
            .Where(c => c.Channel != focusChannel)
            .Take(5)
            .Select(c => (int?)c.Channel)
            .ToList();

        // Padding with null if there are fewer than 5 satellites
        while (smallChannels.Count < 5)
            smallChannels.Add(null);

        // If there are no enabled cameras, the focus stays the value received (can be null-safe)
        int? focusChannelValue = enabled.Count > 0 ? focusChannel : (int?)null;

        return new LayoutDefinition
        {
            Type = LayoutType.Focus,
            Name = LayoutsText.DefinitionFocus,
            Rows = 3,
            Columns = 3,
            Cells = new List<CellDefinition>
            {
                // Large 2x2 camera at the top left
                new(0, 0, focusChannelValue, 0, rowSpan: 2, colSpan: 2),
                // 2 small on the right
                new(0, 2, smallChannels[0], 1),
                new(1, 2, smallChannels[1], 2),
                // 3 small at the bottom
                new(2, 0, smallChannels[2], 3),
                new(2, 1, smallChannels[3], 4),
                new(2, 2, smallChannels[4], 5)
            }
        };
    }

    /// <summary>
    /// Fullscreen layout: a single camera on the whole screen.
    /// If channel does not match an enabled camera the first enabled one is used as a fallback.
    /// </summary>
    public static LayoutDefinition CreateFullscreen(int channel, List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        // Fallback: if channel is not enabled but enabled cameras exist, use the first
        if (enabled.Count > 0 && !enabled.Any(c => c.Channel == channel))
            channel = enabled[0].Channel;

        return new LayoutDefinition
        {
            Type = LayoutType.Fullscreen,
            Name = LayoutsText.DefinitionFullscreen,
            Rows = 1,
            Columns = 1,
            Cells = new List<CellDefinition>
            {
                new(0, 0, channel, 0)
            }
        };
    }
}
