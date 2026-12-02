using CamelotView.Localization;

namespace CamelotView.Models;

/// <summary>
/// Tipi di layout disponibili
/// </summary>
public enum LayoutType
{
    Grid,       // griglia quasi-quadrata, dimensioni dinamiche
    Wide,       // 2 righe orizzontali, dimensioni dinamiche
    Focus,      // 1 grande (2x2) + fino a 5 piccole
    Fullscreen  // 1 sola telecamera a schermo intero
}

/// <summary>
/// Definizione di una cella nel layout
/// </summary>
public class CellDefinition
{
    public int Row { get; set; }
    public int Column { get; set; }
    public int RowSpan { get; set; } = 1;
    public int ColumnSpan { get; set; } = 1;
    public int? CameraChannel { get; set; } // null = cella vuota
    public int Position { get; set; } // posizione nella griglia per drag&drop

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
/// Definisce la struttura di un layout
/// </summary>
public class LayoutDefinition
{
    public LayoutType Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Rows { get; set; }
    public int Columns { get; set; }
    public List<CellDefinition> Cells { get; set; } = new();

    /// <summary>
    /// La disposizione di una forma del catalogo con le telecamere date, posto per posto: il
    /// canale <c>i</c> va nel posto <c>i</c>; un valore nullo, o i posti oltre l'elenco, restano
    /// caselle vuote.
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
    /// Layout a griglia quasi-quadrata: dimensioni calcolate sul numero di telecamere abilitate.
    /// Esempio: 4 cam → 2x2, 9 cam → 3x3, 7 cam → 3x3 con 2 celle vuote.
    /// </summary>
    public static LayoutDefinition CreateGrid(List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        int n = enabled.Count;

        // Nessuna camera abilitata: griglia 1x1 vuota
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
    /// Layout orizzontale su 2 righe: dimensioni calcolate sul numero di telecamere abilitate.
    /// n &lt;= 3: 1 riga x n colonne; n > 3: 2 righe x ceil(n/2) colonne.
    /// </summary>
    public static LayoutDefinition CreateWide(List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        int n = enabled.Count;

        // Nessuna camera abilitata: griglia 1x1 vuota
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
    /// Layout Focus: 1 camera grande (2x2) + fino a 5 piccole.
    /// Se focusChannel non è abilitato viene usata la prima camera abilitata come fallback.
    /// </summary>
    public static LayoutDefinition CreateFocus(int focusChannel = 1, List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        // Fallback: se focusChannel non è tra le abilitate, usa la prima abilitata
        if (enabled.Count > 0 && !enabled.Any(c => c.Channel == focusChannel))
            focusChannel = enabled[0].Channel;

        // Satelliti: abilitate diverse dal focus, prime 5
        var smallChannels = enabled
            .Where(c => c.Channel != focusChannel)
            .Take(5)
            .Select(c => (int?)c.Channel)
            .ToList();

        // Padding a null se ci sono meno di 5 satelliti
        while (smallChannels.Count < 5)
            smallChannels.Add(null);

        // Se non ci sono camere abilitate, il focus resta il valore ricevuto (può essere null-safe)
        int? focusChannelValue = enabled.Count > 0 ? focusChannel : (int?)null;

        return new LayoutDefinition
        {
            Type = LayoutType.Focus,
            Name = LayoutsText.DefinitionFocus,
            Rows = 3,
            Columns = 3,
            Cells = new List<CellDefinition>
            {
                // Camera grande 2x2 in alto a sinistra
                new(0, 0, focusChannelValue, 0, rowSpan: 2, colSpan: 2),
                // 2 piccole a destra
                new(0, 2, smallChannels[0], 1),
                new(1, 2, smallChannels[1], 2),
                // 3 piccole in basso
                new(2, 0, smallChannels[2], 3),
                new(2, 1, smallChannels[3], 4),
                new(2, 2, smallChannels[4], 5)
            }
        };
    }

    /// <summary>
    /// Layout Fullscreen: 1 sola telecamera a schermo intero.
    /// Se channel non corrisponde a una camera abilitata viene usata la prima abilitata come fallback.
    /// </summary>
    public static LayoutDefinition CreateFullscreen(int channel, List<CameraConfig>? cameras = null)
    {
        var enabled = cameras?
            .Where(c => c.Enabled)
            .OrderBy(c => c.Position)
            .ToList()
            ?? new List<CameraConfig>();

        // Fallback: se channel non è abilitato ma esistono camere abilitate, usa la prima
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
