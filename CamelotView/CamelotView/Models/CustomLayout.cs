using System.Text.Json.Serialization;

namespace CamelotView.Models;

/// <summary>
/// A custom layout: a shape of the catalog (<see cref="LayoutShapes"/>) and the
/// camera of each slot, chosen by the user. A slot can stay empty, a camera can be
/// absent, the same camera does not appear twice (whoever reads a hand-edited file keeps
/// the first and leaves the other slots empty).
/// </summary>
public class CustomLayout
{
    /// <summary>Internal id, stable even when the name changes: it ends up in the bar and in the layout on screen.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Id of the shape (<see cref="LayoutShape.Id"/>).</summary>
    [JsonPropertyName("shape")]
    public string Shape { get; set; } = "2x2";

    /// <summary>The channel of each slot, in the order of the shape's slots; null = empty slot.</summary>
    [JsonPropertyName("channels")]
    public List<int?> Channels { get; set; } = new();
}
