using System.Collections.ObjectModel;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>An item of the slot boxes: a camera, or the empty slot.</summary>
public sealed record CameraChoice(int? Channel, string Label)
{
    /// <summary>The empty slot: a new item on every read, equal by value to the others (record).</summary>
    public static CameraChoice Empty => new(null, LayoutsText.EmptySlotChoice);

    /// <summary>The text of the item, also for UI Automation.</summary>
    public override string ToString() => Label;
}

/// <summary>A shape of the gallery: id, name and thumbnail.</summary>
public sealed record ShapeChoice(string Id, string Name, LayoutPreview Preview)
{
    public static ShapeChoice Of(LayoutShape shape) => new(shape.Id, shape.Name, LayoutPreview.FromShape(shape));

    public override string ToString() => Name;
}

/// <summary>A slot of the shape in the editor's diagram, with the box of its camera.</summary>
public sealed partial class SlotViewModel : ObservableObject
{
    private readonly CustomLayoutEditorViewModel? _owner;

    internal SlotViewModel(CustomLayoutEditorViewModel owner, int index, LayoutSlot slot, bool isLarge, IReadOnlyList<CameraChoice> choices, CameraChoice choice)
    {
        Index = index;
        Slot = slot;
        IsLarge = isLarge;
        Choices = choices;
        Choice = choice;
        _owner = owner;     // after the initial choice: that one is not a user request
    }

    public int Index { get; }

    public LayoutSlot Slot { get; }

    /// <summary>The number of the slot for the reader, from 1; slot 1 is the most prominent.</summary>
    public int Number => Index + 1;

    public bool IsLarge { get; }

    public string Label => TextLookup.Format(IsLarge ? LayoutsText.SlotLabelLarge : LayoutsText.SlotLabel, Number);

    public IReadOnlyList<CameraChoice> Choices { get; }

    [ObservableProperty]
    public partial CameraChoice Choice { get; set; }

    partial void OnChoiceChanged(CameraChoice value) => _owner?.Assign(this, value);
}

/// <summary>
/// The editor of a custom layout: name, shape chosen from the gallery (two families:
/// normal screens and wide screens) and the camera of each slot. It works on a copy: the
/// page writes the configuration with "Save". Choosing for a slot a camera that is
/// already in another removes it from that one. Changing shape the choices stay slot by slot, even
/// those of the slots the new shape does not have (they come back on going back to a larger shape).
/// </summary>
public sealed partial class CustomLayoutEditorViewModel : ObservableObject
{
    private readonly List<int?> _channels;

    /// <param name="key">The key of the custom layout being edited; null for a new one.</param>
    /// <param name="name">The starting name.</param>
    /// <param name="shapeId">The starting shape (an unknown one counts as 2×2).</param>
    /// <param name="channels">The starting cameras, slot by slot.</param>
    /// <param name="cameras">The cameras that can be chosen.</param>
    public CustomLayoutEditorViewModel(string? key, string name, string shapeId, IEnumerable<int?> channels, IEnumerable<CameraConfig> cameras)
    {
        Key = key;
        Name = name;
        Cameras = [CameraChoice.Empty, .. cameras.OrderBy(c => c.Channel).Select(c => new CameraChoice(c.Channel, $"CH{c.Channel}: {c.Name}"))];
        // A camera removed from the list, or repeated in a hand-edited file, leaves the slot empty
        var seen = new HashSet<int>();
        _channels = channels.Select(c => c is int channel && Cameras.Any(k => k.Channel == channel) && seen.Add(channel) ? c : null).ToList();
        NormalShapes = LayoutShapes.All.Where(s => !s.Wide).Select(ShapeChoice.Of).ToList();
        WideShapes = LayoutShapes.All.Where(s => s.Wide).Select(ShapeChoice.Of).ToList();

        var shape = LayoutShapes.Find(shapeId) ?? LayoutShapes.Find("2x2")!;
        Shape = shape;
        if (shape.Wide) SelectedWideShape = WideShapes.First(s => s.Id == shape.Id);
        else SelectedNormalShape = NormalShapes.First(s => s.Id == shape.Id);
        UseShape(shape);
    }

    /// <summary>The key of the custom layout in the configuration; null until a new one is saved.</summary>
    public string? Key { get; }

    public bool IsNew => Key == null;

    public string Title => IsNew ? LayoutsText.EditorTitleNewLayout : LayoutsText.EditorTitle;

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>Error to fix before saving (name empty or already used); empty if there is none.</summary>
    [ObservableProperty]
    public partial string Error { get; internal set; } = string.Empty;

    /// <summary>The items of the slot boxes: "empty" and the cameras, by channel.</summary>
    public IReadOnlyList<CameraChoice> Cameras { get; }

    public IReadOnlyList<ShapeChoice> NormalShapes { get; }

    public IReadOnlyList<ShapeChoice> WideShapes { get; }

    /// <summary>The shape chosen among those for normal screens (null if a wide one is chosen).</summary>
    [ObservableProperty]
    public partial ShapeChoice? SelectedNormalShape { get; set; }

    /// <summary>The shape chosen among those for wide screens (null if a normal one is chosen).</summary>
    [ObservableProperty]
    public partial ShapeChoice? SelectedWideShape { get; set; }

    public LayoutShape Shape { get; private set; }

    /// <summary>The slots of the shape, each with its camera.</summary>
    public ObservableCollection<SlotViewModel> Slots { get; } = new();

    [ObservableProperty]
    public partial int Rows { get; private set; }

    [ObservableProperty]
    public partial int Columns { get; private set; }

    /// <summary>The thumbnail of the layout as it will be saved.</summary>
    [ObservableProperty]
    public partial LayoutPreview? Preview { get; private set; }

    /// <summary>The cameras of the slots of the chosen shape, in slot order: what gets saved.</summary>
    public List<int?> Channels => Enumerable.Range(0, Shape.Slots.Count).Select(i => i < _channels.Count ? _channels[i] : null).ToList();

    partial void OnSelectedNormalShapeChanged(ShapeChoice? value)
    {
        if (value == null) return;
        SelectedWideShape = null;
        UseShape(LayoutShapes.Find(value.Id)!);
    }

    partial void OnSelectedWideShapeChanged(ShapeChoice? value)
    {
        if (value == null) return;
        SelectedNormalShape = null;
        UseShape(LayoutShapes.Find(value.Id)!);
    }

    private void UseShape(LayoutShape shape)
    {
        if (Slots.Count > 0 && shape.Id == Shape.Id) return;
        Shape = shape;
        Rows = shape.Rows;
        Columns = shape.Columns;
        Slots.Clear();
        for (int i = 0; i < shape.Slots.Count; i++)
        {
            var channel = i < _channels.Count ? _channels[i] : null;
            var choice = Cameras.FirstOrDefault(c => c.Channel == channel && channel != null) ?? CameraChoice.Empty;
            Slots.Add(new SlotViewModel(this, i, shape.Slots[i], shape.IsLarge(shape.Slots[i]), Cameras, choice));
        }
        UpdatePreview();
    }

    /// <summary>A slot has changed camera: the same camera leaves the other slots.</summary>
    internal void Assign(SlotViewModel slot, CameraChoice choice)
    {
        while (_channels.Count <= slot.Index) _channels.Add(null);
        _channels[slot.Index] = choice.Channel;
        if (choice.Channel != null)
        {
            for (int i = 0; i < _channels.Count; i++)
            {
                if (i == slot.Index || _channels[i] != choice.Channel) continue;
                _channels[i] = null;
                if (i < Slots.Count) Slots[i].Choice = CameraChoice.Empty;
            }
        }
        UpdatePreview();
    }

    private void UpdatePreview() => Preview = LayoutPreview.FromDefinition(LayoutDefinition.FromShape(Shape, Channels));

    /// <summary>The editor of a custom layout already saved.</summary>
    public static CustomLayoutEditorViewModel For(CustomLayout layout, IEnumerable<CameraConfig> cameras) =>
        new(LayoutCatalog.CustomKey(layout.Id), layout.Name, layout.Shape, layout.Channels, cameras);
}
