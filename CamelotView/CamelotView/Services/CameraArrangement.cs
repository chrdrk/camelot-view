using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>What changed by swapping two cameras.</summary>
public enum ArrangementChange
{
    /// <summary>Nothing: one of the two cameras does not exist, or they are the same.</summary>
    None,

    /// <summary>The main camera of the layout changed.</summary>
    FocusChanged,

    /// <summary>The two cameras swapped places.</summary>
    Swapped
}

/// <param name="Change">What changed.</param>
/// <param name="FocusCamera">The new main camera, if it changed.</param>
/// <param name="FirstName">Name of the first swapped camera.</param>
/// <param name="SecondName">Name of the second.</param>
public sealed record ArrangementResult(ArrangementChange Change, int FocusCamera = 0, string FirstName = "", string SecondName = "");

/// <summary>
/// The swap of two cameras in the layout, requested by dragging a tile onto another or from a
/// tile's menu. It works on the configuration and nothing else: the caller saves and redraws.
/// </summary>
public static class CameraArrangement
{
    /// <param name="config">The configuration to modify.</param>
    /// <param name="hasMainCamera">True in layouts with a main camera larger than the others.</param>
    /// <param name="source">The dragged camera (or the one the swap starts from).</param>
    /// <param name="target">The camera it is dropped onto.</param>
    /// <remarks>
    /// In layouts with a main camera, swapping with the main camera, in either direction, makes
    /// the other camera the main one: the positions do not change. Two secondary cameras, and
    /// any pair in a grid, swap places.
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
