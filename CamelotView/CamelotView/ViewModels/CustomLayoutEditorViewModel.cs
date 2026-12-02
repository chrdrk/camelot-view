using System.Collections.ObjectModel;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Una voce delle caselle dei posti: una telecamera, o il posto vuoto.</summary>
public sealed record CameraChoice(int? Channel, string Label)
{
    /// <summary>Il posto vuoto: una voce nuova a ogni lettura, uguale per valore alle altre (record).</summary>
    public static CameraChoice Empty => new(null, LayoutsText.EmptySlotChoice);

    /// <summary>Il testo della voce, anche per UI Automation.</summary>
    public override string ToString() => Label;
}

/// <summary>Una forma della galleria: identificativo, nome e miniatura.</summary>
public sealed record ShapeChoice(string Id, string Name, LayoutPreview Preview)
{
    public static ShapeChoice Of(LayoutShape shape) => new(shape.Id, shape.Name, LayoutPreview.FromShape(shape));

    public override string ToString() => Name;
}

/// <summary>Un posto della forma nello schema dell'editor, con la casella della sua telecamera.</summary>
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
        _owner = owner;     // dopo la scelta iniziale: quella non è una richiesta dell'utente
    }

    public int Index { get; }

    public LayoutSlot Slot { get; }

    /// <summary>Il numero del posto per chi legge, da 1; il posto 1 è il più in evidenza.</summary>
    public int Number => Index + 1;

    public bool IsLarge { get; }

    public string Label => TextLookup.Format(IsLarge ? LayoutsText.SlotLabelLarge : LayoutsText.SlotLabel, Number);

    public IReadOnlyList<CameraChoice> Choices { get; }

    [ObservableProperty]
    public partial CameraChoice Choice { get; set; }

    partial void OnChoiceChanged(CameraChoice value) => _owner?.Assign(this, value);
}

/// <summary>
/// L'editor di una disposizione personalizzata: nome, forma scelta dalla galleria (due famiglie:
/// schermi normali e schermi larghi) e la telecamera di ogni posto. Lavora su una copia: la
/// configurazione la scrive la pagina con «Salva». Scegliere per un posto una telecamera che sta
/// già in un altro la toglie da quello. Cambiando forma le scelte restano posto per posto, anche
/// quelle dei posti che la forma nuova non ha (tornano se si torna a una forma più grande).
/// </summary>
public sealed partial class CustomLayoutEditorViewModel : ObservableObject
{
    private readonly List<int?> _channels;

    /// <param name="key">La chiave della personalizzata che si modifica; null per una nuova.</param>
    /// <param name="name">Il nome di partenza.</param>
    /// <param name="shapeId">La forma di partenza (una sconosciuta vale 2×2).</param>
    /// <param name="channels">Le telecamere di partenza, posto per posto.</param>
    /// <param name="cameras">Le telecamere che si possono scegliere.</param>
    public CustomLayoutEditorViewModel(string? key, string name, string shapeId, IEnumerable<int?> channels, IEnumerable<CameraConfig> cameras)
    {
        Key = key;
        Name = name;
        Cameras = [CameraChoice.Empty, .. cameras.OrderBy(c => c.Channel).Select(c => new CameraChoice(c.Channel, $"CH{c.Channel}: {c.Name}"))];
        // Una telecamera tolta dall'elenco, o ripetuta in un file ritoccato a mano, lascia il posto vuoto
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

    /// <summary>La chiave della personalizzata in configurazione; null finché una nuova non è salvata.</summary>
    public string? Key { get; }

    public bool IsNew => Key == null;

    public string Title => IsNew ? LayoutsText.EditorTitleNewLayout : LayoutsText.EditorTitle;

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>Errore da correggere prima di salvare (nome vuoto o già usato); vuoto se non ce n'è.</summary>
    [ObservableProperty]
    public partial string Error { get; internal set; } = string.Empty;

    /// <summary>Le voci delle caselle dei posti: «vuoto» e le telecamere, per canale.</summary>
    public IReadOnlyList<CameraChoice> Cameras { get; }

    public IReadOnlyList<ShapeChoice> NormalShapes { get; }

    public IReadOnlyList<ShapeChoice> WideShapes { get; }

    /// <summary>La forma scelta fra quelle per schermi normali (null se è scelta una larga).</summary>
    [ObservableProperty]
    public partial ShapeChoice? SelectedNormalShape { get; set; }

    /// <summary>La forma scelta fra quelle per schermi larghi (null se è scelta una normale).</summary>
    [ObservableProperty]
    public partial ShapeChoice? SelectedWideShape { get; set; }

    public LayoutShape Shape { get; private set; }

    /// <summary>I posti della forma, ognuno con la sua telecamera.</summary>
    public ObservableCollection<SlotViewModel> Slots { get; } = new();

    [ObservableProperty]
    public partial int Rows { get; private set; }

    [ObservableProperty]
    public partial int Columns { get; private set; }

    /// <summary>La miniatura della disposizione come verrà salvata.</summary>
    [ObservableProperty]
    public partial LayoutPreview? Preview { get; private set; }

    /// <summary>Le telecamere dei posti della forma scelta, nell'ordine dei posti: ciò che si salva.</summary>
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

    /// <summary>Un posto ha cambiato telecamera: la stessa telecamera esce dagli altri posti.</summary>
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

    /// <summary>L'editor di una personalizzata già salvata.</summary>
    public static CustomLayoutEditorViewModel For(CustomLayout layout, IEnumerable<CameraConfig> cameras) =>
        new(LayoutCatalog.CustomKey(layout.Id), layout.Name, layout.Shape, layout.Channels, cameras);
}
