using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Hmi;

/// <summary>Obsługa dotyku ekranu HMI.</summary>
public static class HmiTouch
{
    /// <summary>
    /// Przycisk chwilowy: wciśnięcie ustawia bit, zwolnienie go zeruje.
    /// Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>True, gdy bit został zapisany; false dla adresu spoza pamięci lub operandu niebitowego.</returns>
    public static bool Press(PlcMemory memory, OperandAddress address, bool pressed)
    {
        ArgumentNullException.ThrowIfNull(memory);

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Adres z projektu może wykraczać poza układ pamięci — dotyk jest wtedy ignorowany, bez wyjątku.
        if (!address.Type.IsBit() || !memory.Contains(address))
        {
            return false;
        }

        memory.SetBit(address, pressed);
        return true;
    }

    /// <summary>
    /// Dotyk wykresu trendu: na wierzch przechodzi następna krzywa, po ostatniej znowu pierwsza.
    /// Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <param name="memory">Pamięć sterownika.</param>
    /// <param name="address">Rejestr z numerem krzywej na wierzchu (od 1).</param>
    /// <param name="curveCount">Liczba krzywych wykresu.</param>
    /// <returns>True po zapisie; false dla adresu spoza pamięci, operandu nieliczbowego lub wykresu bez krzywych.</returns>
    public static bool NextCurve(PlcMemory memory, OperandAddress address, int curveCount)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (curveCount < 1 || !HmiScreenBuilder.IsWritableRegister(memory, address) || address.Type == OperandType.MF)
        {
            return false;
        }

        memory.SetNumber(address, (HmiGraphBuilder.FrontCurve(memory.GetNumber(address), curveCount) % curveCount) + 1);
        return true;
    }
}
