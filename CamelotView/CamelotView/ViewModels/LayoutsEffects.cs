namespace CamelotView.ViewModels;

/// <summary>
/// What the "Layouts" page asks the user with a modal window. The view
/// code passes the real windows, the tests answers written in advance.
/// </summary>
/// <param name="Confirm">A yes/no question (title, question): true if the answer is yes.</param>
/// <param name="AskName">A name to type (title, explanation, proposed name): null if the user gives up.</param>
public sealed record LayoutsEffects(
    Func<string, string, bool> Confirm,
    Func<string, string, string, string?> AskName);
