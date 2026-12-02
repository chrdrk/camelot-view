namespace CamelotView.UiTests;

/// <summary>
/// A UI test. It is skipped, with the reason, if the tests were not requested
/// (variable CAMELOTVIEW_UI_TESTS other than 1), if CamelotView is already open (an instance
/// started by someone else is never closed) or if the Windows session is locked. So a plain
/// "dotnet test" opens no windows.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        var reason = AppUnderTest.SkipReason();
        if (reason != null) Skip = reason;
    }
}
