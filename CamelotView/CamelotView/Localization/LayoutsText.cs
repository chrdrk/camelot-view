using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts of the Layouts page, of the custom-layout editor, and the names of the built-in layouts,
/// of the layout kinds and of the shapes, wherever they are shown.
/// </summary>
public static class LayoutsText
{
    private static readonly ResourceManager Resources = new(typeof(LayoutsText));

    // Page header and list actions
    public static string PageTitle => Get();
    public static string PageHelp => Get();
    public static string NewButton => Get();
    public static string NewButtonTip => Get();
    public static string DuplicateButton => Get();
    public static string DuplicateButtonTip => Get();
    public static string DeleteButton => Get();
    public static string DeleteButtonTip => Get();
    public static string DeleteButtonTipNoSelection => Get();
    public static string DeleteButtonTipLast => Get();
    public static string RestoreButton => Get();
    public static string RestoreButtonTip => Get();
    public static string RestoreButtonTipNothing => Get();
    public static string SavePhotoButton => Get();
    public static string SavePhotoButtonTip => Get();

    // List of layouts
    public static string LayoutList => Get();
    public static string InBarCheckBox => Get();
    public static string InBarCheckBoxTip => Get();
    public static string MoveUpInBar => Get();
    public static string MoveDownInBar => Get();
    /// <summary>{0} = layouts in the bar, {1} = maximum.</summary>
    public static string BarSummary => Get();

    // Selected built-in or named layout
    public static string InfoAutomatic => Get();
    public static string InfoPhoto => Get();

    // Custom-layout editor
    public static string EditorTitleNewLayout => Get();
    public static string EditorTitle => Get();
    public static string Cancel => Get();
    public static string Save => Get();
    public static string NameLabel => Get();
    public static string NameBox => Get();
    public static string NormalShapesLabel => Get();
    public static string NormalShapesList => Get();
    public static string WideShapesLabel => Get();
    public static string WideShapesList => Get();
    public static string SlotsLabel => Get();
    public static string SlotsHelp => Get();
    public static string SlotGrid => Get();
    /// <summary>{0} = slot number, from 1.</summary>
    public static string SlotLabel => Get();
    /// <summary>{0} = slot number, from 1.</summary>
    public static string SlotLabelLarge => Get();
    public static string EmptySlotChoice => Get();

    // Outcomes, errors and questions
    /// <summary>{0} = layout name.</summary>
    public static string AddedToBar => Get();
    /// <summary>{0} = layout name.</summary>
    public static string RemovedFromBar => Get();
    /// <summary>{0} = maximum number of layouts in the bar.</summary>
    public static string BarFull => Get();
    public static string NewLayoutName => Get();
    /// <summary>{0} = name of the layout that is copied.</summary>
    public static string CopyName => Get();
    public static string ChooseShapeAndCameras => Get();
    public static string DeleteTitle => Get();
    /// <summary>{0} = layout name.</summary>
    public static string DeleteQuestion => Get();
    /// <summary>{0} = layout name.</summary>
    public static string DeleteAutomaticQuestion => Get();
    /// <summary>{0} = layout name.</summary>
    public static string Deleted => Get();
    /// <summary>{0} = how many built-in layouts came back (1).</summary>
    public static string RestoredOne => Get();
    /// <summary>{0} = how many built-in layouts came back.</summary>
    public static string RestoredMany => Get();
    public static string SavePhotoTitle => Get();
    public static string SavePhotoPrompt => Get();
    /// <summary>{0} = the name typed.</summary>
    public static string NameTakenChooseAnother => Get();
    /// <summary>{0} = name of the layout that would be overwritten.</summary>
    public static string OverwriteQuestion => Get();
    public static string ErrorNameRequired => Get();
    /// <summary>{0} = the name typed.</summary>
    public static string ErrorNameTaken => Get();
    /// <summary>{0} = layout name.</summary>
    public static string Saved => Get();
    public static string ChangesDiscarded => Get();

    // Kinds of layout
    public static string KindAutomatic => Get();
    public static string KindPhoto => Get();
    public static string KindCustom => Get();

    // Built-in layouts: names on the buttons and in the list
    public static string AutomaticGrid => Get();
    public static string AutomaticWide => Get();
    public static string AutomaticFocus => Get();
    public static string AutomaticFullscreen => Get();

    // Built-in layouts: names of the computed layout (status bar of the live view)
    public static string DefinitionWide => Get();
    public static string DefinitionFocus => Get();
    public static string DefinitionFullscreen => Get();

    // Shapes of the catalog (the uniform grids are named by their size: "2×2")
    public static string ShapeOneLargeFive => Get();
    public static string ShapeOneLargeSeven => Get();
    public static string ShapeTwoLargeEight => Get();
    public static string ShapeOneLargeCenterTwelve => Get();
    public static string ShapeWideOneLargeThree => Get();
    public static string ShapeWideTwoLargeFour => Get();
    public static string ShapeWideFourMediumThree => Get();
    public static string ShapeWideOneLargeEight => Get();
    public static string ShapeWideThreeByFour => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
