namespace G19Control.Installer;

/// <summary>
/// The one interactive installer question. It runs inside the elevated process so it is not
/// hidden behind the UAC relaunch, and it has a non-interactive fallback for automation.
/// </summary>
internal static class ConsolePrompts
{
    public static bool AskBridge()
    {
        Console.WriteLine();
        Console.WriteLine("LGS-Applet-Kompatibilität");
        Console.WriteLine();
        Console.WriteLine("Möchtest du die Logitech-Gaming-Software-Applets über die G19Control-Bridge ausführen?");
        Console.WriteLine();
        Console.WriteLine("Die Bridge ermöglicht kompatiblen originalen LGS-Applets die Kommunikation mit G19Control.");
        Console.WriteLine("Dafür wird eine systemweite Windows-Registrierung angepasst. Vorhandene Einträge werden gesichert.");
        Console.WriteLine();
        Console.WriteLine("[x] LGS-Applet-Bridge aktivieren");
        Console.WriteLine("Die Auswahl kann später jederzeit in den Einstellungen geändert werden.");
        Console.WriteLine();

        if (Console.IsInputRedirected)
        {
            Console.WriteLine("Keine interaktive Eingabe möglich – die Bridge bleibt deaktiviert.");
            return false;
        }

        Console.Write("Auswahl bestätigen mit Enter (oder 'n' für Nein): ");
        var answer = Console.ReadLine()?.Trim();
        return string.IsNullOrEmpty(answer)
            || answer.Equals("j", StringComparison.OrdinalIgnoreCase)
            || answer.Equals("ja", StringComparison.OrdinalIgnoreCase)
            || answer.Equals("y", StringComparison.OrdinalIgnoreCase);
    }
}
