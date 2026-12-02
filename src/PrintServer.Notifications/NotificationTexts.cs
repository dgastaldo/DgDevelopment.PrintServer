using System.Globalization;

namespace PrintServer.Notifications;

/// <summary>The words of the messages, in English and Italian.</summary>
public static class NotificationTexts
{
    private static readonly Dictionary<string, (string English, string Italian)> Catalog = new(StringComparer.Ordinal)
    {
        ["failed.title"] = ("Print failed: {0}", "Stampa fallita: {0}"),
        ["failed.message"] = ("The job '{0}' for {1} failed after {2} attempts. {3}", "Il lavoro '{0}' per {1} è fallito dopo {2} tentativi. {3}"),
        ["stalled.title"] = ("Print stalled: {0}", "Stampa ferma: {0}"),
        ["stalled.message"] = ("The job '{0}' for {1} is stalled. {2}", "Il lavoro '{0}' per {1} è fermo. {2}"),
        ["flip.title"] = ("Paper to flip: {0}", "Foglio da capovolgere: {0}"),
        ["flip.message"] = ("The front pages of '{0}' are printed on {1}: flip the paper and press Continue ({2} minutes ago).", "Le pagine fronte di '{0}' sono stampate su {1}: capovolgi i fogli e premi Continua (da {2} minuti)."),
        ["completed.title"] = ("Printed: {0}", "Stampato: {0}"),
        ["completed.message"] = ("The job '{0}' was printed on {1}.", "Il lavoro '{0}' è stato stampato su {1}."),
        ["printer.title"] = ("Printer {0}: {1}", "Stampante {0}: {1}"),
        ["printer.message"] = ("The printer {0} has a problem ({1}) since {2} minutes.", "La stampante {0} ha un problema ({1}) da {2} minuti."),
        ["certificate.title"] = ("HTTPS certificate ends in {0} days", "Il certificato HTTPS scade tra {0} giorni"),
        ["certificate.expired.title"] = ("HTTPS certificate expired", "Certificato HTTPS scaduto"),
        ["certificate.message"] = ("The certificate for {0} ends on {1}. Check the renewal: printserver https status", "Il certificato per {0} scade il {1}. Controlla il rinnovo: printserver https status"),
        ["certificate.expired.message"] = ("The certificate for {0} expired on {1}. Renew it: printserver https renew", "Il certificato per {0} è scaduto il {1}. Rinnovalo: printserver https renew"),
        ["locked.title"] = ("Account locked: {0}", "Account bloccato: {0}"),
        ["locked.message"] = ("The user '{0}' was locked after too many wrong passphrases, until {1}.", "L'utente '{0}' è stato bloccato dopo troppe passphrase sbagliate, fino alle {1}."),
        ["test.title"] = ("PrintServer test", "Prova di PrintServer"),
        ["test.message"] = ("If you read this, the notifications of {0} work.", "Se leggi questo, gli avvisi di {0} funzionano."),
        ["issue.offline"] = ("offline", "non raggiungibile"),
        ["issue.paper"] = ("out of paper", "carta finita"),
        ["issue.toner"] = ("out of toner", "toner finito"),
        ["issue.jam"] = ("paper jam", "carta inceppata"),
        ["issue.door"] = ("door open", "sportello aperto"),
        ["issue.error"] = ("error", "errore"),
        ["none"] = ("no more detail", "nessun altro dettaglio"),
    };

    public static string Get(string language, string key, params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var (english, italian) = Catalog[key];
        var format = string.Equals(language, "it", StringComparison.OrdinalIgnoreCase) ? italian : english;
        return string.Format(CultureInfo.InvariantCulture, format, arguments);
    }
}
