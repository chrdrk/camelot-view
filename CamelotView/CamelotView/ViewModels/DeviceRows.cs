namespace CamelotView.ViewModels;

// Le righe delle schede della pagina Dispositivo, collegate alle tabelle della vista. Sono
// fotografie di una lettura: si sostituiscono in blocco, non cambiano dopo.

/// <summary>Riga «etichetta: valore» delle schede informative.</summary>
public class InfoRow
{
    public InfoRow(string label, string value)
    {
        Label = label;
        Value = value;
    }

    public string Label { get; }
    public string Value { get; }
}

public class DiskRow
{
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string StateText { get; set; } = string.Empty;

    /// <summary>Peso della parte occupata nella barra di occupazione (MB).</summary>
    public long UsedMb { get; set; }

    /// <summary>Peso della parte libera nella barra di occupazione (MB).</summary>
    public long FreeMb { get; set; } = 1;
}

public class ChannelRow
{
    public int Channel { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Ip { get; set; } = string.Empty;
    public string Port { get; set; } = string.Empty;
    public string Protocol { get; set; } = string.Empty;
    public string Mac { get; set; } = string.Empty;
}

public class PlanRow
{
    public int Channel { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
    public string Schedule { get; set; } = string.Empty;
    public string PrePost { get; set; } = string.Empty;
}

public class MotionRow
{
    public int Channel { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Enabled { get; set; } = string.Empty;
    public string Sensitivity { get; set; } = string.Empty;
    public string Area { get; set; } = string.Empty;
}

public class UserRow
{
    public string UserName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
}

public class SessionRow
{
    public string Origin { get; set; } = string.Empty;
    public int Count { get; set; }
    public string Users { get; set; } = string.Empty;
    public string LastLogin { get; set; } = string.Empty;
}
