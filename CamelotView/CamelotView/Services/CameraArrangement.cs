using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>Cosa è cambiato scambiando due telecamere.</summary>
public enum ArrangementChange
{
    /// <summary>Niente: una delle due telecamere non esiste, o sono la stessa.</summary>
    None,

    /// <summary>È cambiata la telecamera principale della disposizione.</summary>
    FocusChanged,

    /// <summary>Le due telecamere si sono scambiate di posto.</summary>
    Swapped
}

/// <param name="Change">Cosa è cambiato.</param>
/// <param name="FocusCamera">La nuova telecamera principale, se è cambiata.</param>
/// <param name="FirstName">Nome della prima telecamera scambiata.</param>
/// <param name="SecondName">Nome della seconda.</param>
public sealed record ArrangementResult(ArrangementChange Change, int FocusCamera = 0, string FirstName = "", string SecondName = "");

/// <summary>
/// Lo scambio di due telecamere nella disposizione, chiesto trascinando un riquadro su un altro o
/// dal menu di un riquadro. Lavora sulla configurazione e basta: chi la chiama salva e ridisegna.
/// </summary>
public static class CameraArrangement
{
    /// <param name="config">La configurazione da modificare.</param>
    /// <param name="hasMainCamera">Vero nelle disposizioni con una telecamera principale più grande delle altre.</param>
    /// <param name="source">La telecamera trascinata (o quella da cui parte lo scambio).</param>
    /// <param name="target">La telecamera su cui la si porta.</param>
    /// <remarks>
    /// Nelle disposizioni con una principale, scambiare con la principale, in un verso o
    /// nell'altro, rende principale l'altra telecamera: le posizioni non cambiano. Due telecamere
    /// secondarie, e qualunque coppia in una griglia, si scambiano di posto.
    /// </remarks>
    public static ArrangementResult Exchange(AppConfig config, bool hasMainCamera, int source, int target)
    {
        if (source == target) return new ArrangementResult(ArrangementChange.None);

        if (hasMainCamera)
        {
            int main = config.Layout.FocusCamera;
            int? newMain = target == main ? source
                : source == main ? target
                : null;
            if (newMain is int channel)
            {
                config.Layout.FocusCamera = channel;
                return new ArrangementResult(ArrangementChange.FocusChanged, channel);
            }
        }

        var first = config.Cameras.FirstOrDefault(c => c.Channel == source);
        var second = config.Cameras.FirstOrDefault(c => c.Channel == target);
        if (first == null || second == null) return new ArrangementResult(ArrangementChange.None);

        (first.Position, second.Position) = (second.Position, first.Position);
        return new ArrangementResult(ArrangementChange.Swapped, FirstName: first.Name, SecondName: second.Name);
    }
}
