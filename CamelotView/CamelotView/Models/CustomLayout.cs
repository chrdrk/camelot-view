using System.Text.Json.Serialization;

namespace CamelotView.Models;

/// <summary>
/// Una disposizione personalizzata: una forma del catalogo (<see cref="LayoutShapes"/>) e la
/// telecamera di ogni posto, scelte dall'utente. Un posto può restare vuoto, una telecamera può non
/// comparire, la stessa telecamera non compare due volte (chi legge un file ritoccato a mano tiene
/// la prima e lascia vuoti gli altri posti).
/// </summary>
public class CustomLayout
{
    /// <summary>Identificativo interno, stabile anche se cambia il nome: finisce nella barra e nella disposizione a video.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Identificativo della forma (<see cref="LayoutShape.Id"/>).</summary>
    [JsonPropertyName("shape")]
    public string Shape { get; set; } = "2x2";

    /// <summary>Il canale di ogni posto, nell'ordine dei posti della forma; null = posto vuoto.</summary>
    [JsonPropertyName("channels")]
    public List<int?> Channels { get; set; } = new();
}
