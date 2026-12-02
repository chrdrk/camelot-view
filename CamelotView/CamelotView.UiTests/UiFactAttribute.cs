namespace CamelotView.UiTests;

/// <summary>
/// Una prova dell'interfaccia. Viene saltata, con il motivo, se le prove non sono state chieste
/// (variabile CAMELOTVIEW_UI_TESTS diversa da 1), se CamelotView è già aperto (non si chiude
/// mai un'istanza avviata da altri) o se la sessione di Windows è bloccata. Così un normale
/// «dotnet test» non apre finestre.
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
