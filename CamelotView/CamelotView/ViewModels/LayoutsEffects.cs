namespace CamelotView.ViewModels;

/// <summary>
/// Ciò che la pagina «Disposizioni» chiede all'utente con una finestra modale. Il codice della
/// vista passa le finestre vere, le prove risposte scritte in anticipo.
/// </summary>
/// <param name="Confirm">Una domanda sì/no (titolo, domanda): vero se la risposta è sì.</param>
/// <param name="AskName">Un nome da scrivere (titolo, spiegazione, nome proposto): null se l'utente rinuncia.</param>
public sealed record LayoutsEffects(
    Func<string, string, bool> Confirm,
    Func<string, string, string, string?> AskName);
