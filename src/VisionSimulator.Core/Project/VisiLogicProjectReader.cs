using System.Data;
using System.Data.OleDb;
using System.Globalization;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Project;

/// <summary>Czyta projekt VisiLogic z bazy Jet 4.0 (x86: provider Jet, x64: provider ACE).</summary>
public sealed class VisiLogicProjectReader : IProjectReader
{
    /// <summary>Tabele, które czyta symulator; pozostałe trafiają do ostrzeżeń i eksportu schematu.</summary>
    public static readonly IReadOnlySet<string> ReadTables = new HashSet<string>(
        ["HW_Elements", "HW_Elements_Operands", "LdrOperands", "LdrFunctions", "LdrStrips", "LdrElements", "LdrElmsOprs", "Pages", "HMI_Elements", "HMI_Operands", "HMIJumps", "HMI_Palettes", "tblFonts", "Trends", "Curves"],
        StringComparer.OrdinalIgnoreCase);

    private readonly VisiLogicDatabaseOptions _options;

    public VisiLogicProjectReader(VisiLogicDatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public Task<VisiLogicProject> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // [ARCHITEKTURA I ADR]
        // Provider OLE DB nie ma prawdziwego API asynchronicznego; odczyt idzie na wątek puli,
        // żeby nie blokować UI. Anulowanie jest sprawdzane między tabelami.
        return Task.Run(() => Read(path, cancellationToken), cancellationToken);
    }

    private VisiLogicProject Read(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Nie znaleziono pliku projektu.", path);
        }

        var warnings = new List<string>();
        using var database = TemporaryDatabase.Create(path);
        using var connection = _options.OpenConnection(database.FilePath, readOnly: true);

        var (controller, modules) = TryRead<(string, IReadOnlyList<HardwareModule>)>(
            warnings, "HW_Elements", () => ReadHardware(connection), (string.Empty, Array.Empty<HardwareModule>()));
        var ioPoints = TryRead(warnings, "HW_Elements_Operands", () => ReadIoPoints(connection, warnings), []);
        cancellationToken.ThrowIfCancellationRequested();

        var operands = TryRead(warnings, "LdrOperands", () => ReadOperandRows(connection), []);
        var constants = BuildConstants(operands);
        var floatConstants = BuildFloatConstants(operands);
        cancellationToken.ThrowIfCancellationRequested();

        var subroutines = TryRead(warnings, "LdrFunctions/LdrStrips/LdrElements/LdrElmsOprs", () => ReadLadder(connection, constants, floatConstants, warnings), []);
        cancellationToken.ThrowIfCancellationRequested();

        var displays = TryRead(warnings, "Pages/HMI_Elements", () => ReadDisplays(connection, constants, warnings), []);
        var trends = TryRead(warnings, "Trends/Curves", () => ReadTrends(connection), []);
        var palette = TryRead(warnings, "HMI_Palettes", () => ReadPalette(connection), []);
        var fonts = TryRead(warnings, "tblFonts", () => ReadFonts(connection), []);
        cancellationToken.ThrowIfCancellationRequested();

        // [ZADANIA DO WYKONANIA (TODO)]
        // Data Tables (receptury): tabele rozpoznawane z eksportu schematu, odczyt w kolejnym kroku etapu 1.
        var schema = TryRead(warnings, "schemat bazy", () => ReadSchema(connection), []);
        var unread = schema.Where(t => !t.IsReadBySimulator).Select(t => t.Name).ToList();
        if (unread.Count > 0)
        {
            warnings.Add($"Tabele nieobsługiwane przez symulator ({unread.Count}): {string.Join(", ", unread)}.");
        }

        return new VisiLogicProject(
            path,
            Path.GetFileNameWithoutExtension(path),
            controller,
            modules,
            subroutines,
            operands.Where(o => !VisiLogicOperandCodes.IsConstant(o.TypeCode)).ToList(),
            displays,
            schema,
            warnings)
        {
            HmiPalette = palette,
            HmiFonts = fonts,
            IoPoints = ioPoints,
            HmiTrends = trends,
        };
    }

    private static List<DatabaseTable> ReadSchema(OleDbConnection connection)
    {
        // [INTENCJA I POWÓD DZIAŁANIA]
        // Schemat (nazwy tabel, kolumn, typy, liczby wierszy) pozwala rozpoznać nieopisane tabele VisiLogic
        // (np. Data Tables) bez eksportowania wartości z projektu klienta.
        var tables = new List<DatabaseTable>();
        using var tableInfo = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, [null, null, null, "TABLE"]);
        if (tableInfo is null)
        {
            return tables;
        }

        foreach (DataRow row in tableInfo.Rows)
        {
            var name = Convert.ToString(row["TABLE_NAME"], CultureInfo.InvariantCulture) ?? string.Empty;

            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Nazwa trafia do SQL w nawiasach [ ]; Jet nie ma sekwencji ucieczki dla ']', więc taką tabelę pomijamy.
            if (name.Length == 0 || name.Contains(']', StringComparison.Ordinal))
            {
                continue;
            }

            tables.Add(new DatabaseTable(name, CountRows(connection, name), ReadTables.Contains(name), ReadColumns(connection, name)));
        }

        return tables.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<DatabaseColumn> ReadColumns(OleDbConnection connection, string table)
    {
        using var columnInfo = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Columns, [null, null, table, null]);
        if (columnInfo is null)
        {
            return [];
        }

        return columnInfo.Rows
            .Cast<DataRow>()
            .OrderBy(r => Convert.ToInt64(r["ORDINAL_POSITION"], CultureInfo.InvariantCulture))
            .Select(r => new DatabaseColumn(
                Convert.ToString(r["COLUMN_NAME"], CultureInfo.InvariantCulture) ?? string.Empty,
                ((OleDbType)Convert.ToInt32(r["DATA_TYPE"], CultureInfo.InvariantCulture)).ToString()))
            .ToList();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Nazwa tabeli pochodzi ze schematu bazy, nie od użytkownika; nazwy z ']' są odrzucane w ReadSchema.")]
    private static int CountRows(OleDbConnection connection, string table)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM [{table}]";
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch (OleDbException)
        {
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Tabela bez uprawnień odczytu lub połączona zewnętrznie: schemat zostaje, liczba wierszy nieznana.
            return -1;
        }
    }

    private static T TryRead<T>(List<string> warnings, string tables, Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (OleDbException ex)
        {
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Plik .vlx (sam podprogram) nie ma tabel sprzętu ani ekranów; brak tabeli to ostrzeżenie, nie błąd.
            warnings.Add($"{tables}: {ex.Message}");
            return fallback;
        }
    }

    private static (string Controller, IReadOnlyList<HardwareModule> Modules) ReadHardware(OleDbConnection connection)
    {
        var columns = ColumnNames(connection, "HW_Elements");
        var elements = new List<(int GeneralType, HardwareModule Module)>();
        using var reader = Execute(
            connection,
            $"SELECT ElementModel, ElementPosition, RailIndex, {ColumnOr(columns, "GeneralType", "0")} FROM HW_Elements");
        while (reader.Read())
        {
            var model = Text(reader, "ElementModel");
            if (model.Length > 0)
            {
                elements.Add((
                    Int(reader, "GeneralType"),
                    new HardwareModule(Int(reader, "ElementPosition", -1), Int(reader, "RailIndex"), model)));
            }
        }

        return SplitHardware(elements);
    }

    // Rodzaj wiersza HW_Elements (GeneralType): 1 = jednostka, 2 = jej wbudowane I/O albo snap-in, 3 = moduł na szynie.
    private const int ControllerGeneralType = 1;

    /// <summary>Oddziela jednostkę centralną od modułów I/O.</summary>
    internal static (string Controller, IReadOnlyList<HardwareModule> Modules) SplitHardware(
        IReadOnlyList<(int GeneralType, HardwareModule Module)> elements)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Pozycję -1 mają: jednostka, jej wbudowane I/O i moduł snap-in, a kolejność wierszy jest dowolna. Jednostkę
        // wskazuje GeneralType; sama pozycja rozstrzyga tylko wtedy, gdy projekt nie podaje rodzaju.
        var unit =
            elements.FirstOrDefault(e => e.GeneralType == ControllerGeneralType).Module
            ?? elements.FirstOrDefault(e => e.Module.Position == -1).Module;
        if (unit is null)
        {
            return (string.Empty, elements.Select(e => e.Module).OrderBy(m => m.Position).ToList());
        }

        // Wbudowane I/O rozwija nazwę jednostki do pełnego modelu („V350-35” i „V350-35-R34”), więc to jedno urządzenie.
        // Snap-in ma nazwę innej rodziny („V200-18-E2B”) i zostaje na liście modułów.
        var builtIn = elements.FirstOrDefault(
            e => e.Module.Position == -1 && e.Module.Model.StartsWith(unit.Model + "-", StringComparison.OrdinalIgnoreCase)).Module;
        var modules = elements
            .Select(e => e.Module)
            .Where(m => !ReferenceEquals(m, unit) && !ReferenceEquals(m, builtIn))
            .OrderBy(m => m.Position)
            .ToList();
        return ((builtIn ?? unit).Model, modules);
    }

    private static IReadOnlyList<IoPoint> ReadIoPoints(OleDbConnection connection, List<string> warnings)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Kolumna sieci i jednostek nie występuje w każdej wersji formatu projektu; bez nich operand jest lokalny,
        // a wejście analogowe pracuje w trybie normalnym.
        var columns = ColumnNames(connection, "HW_Elements_Operands");
        var sql =
            "SELECT e.[RailIndex], e.[ElementPosition], e.[ElementModel], o.[IOGeneralType], o.[IOType], o.[OperandIndex], " +
            $"o.[HW_Elmnt_Oprnd_Type], o.[HW_Elmnt_Oprnd_Adrs], {ColumnOr(columns, "HW_Elmnt_Oprnd_NetworkId", "0")}, {ColumnOr(columns, "Units", "0")} " +
            "FROM HW_Elements AS e INNER JOIN HW_Elements_Operands AS o ON e.[ElementID] = o.[ElementID]";

        var rows = new List<HardwareIoRow>();
        using (var reader = Execute(connection, sql))
        {
            while (reader.Read())
            {
                rows.Add(new HardwareIoRow(
                    Int(reader, "RailIndex", -1),
                    Int(reader, "ElementPosition", -1),
                    Text(reader, "ElementModel"),
                    Int(reader, "IOGeneralType"),
                    Int(reader, "IOType"),
                    Int(reader, "OperandIndex", -1),
                    Int(reader, "HW_Elmnt_Oprnd_Type"),
                    Int(reader, "HW_Elmnt_Oprnd_Adrs", -1),
                    Int(reader, "HW_Elmnt_Oprnd_NetworkId"),
                    Int(reader, "Units")));
            }
        }

        var points = HardwareIoMap.Build(rows, out var skipped);
        if (skipped.Count > 0)
        {
            warnings.Add($"Funkcje I/O bez podglądu w panelu wejść i wyjść ({skipped.Count}): {string.Join("; ", skipped)}.");
        }

        return points;
    }

    private static List<OperandInfo> ReadOperandRows(OleDbConnection connection)
    {
        var operands = new List<OperandInfo>();
        using var reader = Execute(connection, "SELECT OprndType, OprndAddress, OprndDescription, OprndPowerUp, OprndEnablePowerUp FROM LdrOperands");
        while (reader.Read())
        {
            var code = Int(reader, "OprndType");
            var address = Int(reader, "OprndAddress");
            operands.Add(new OperandInfo(
                code,
                address,
                ToMemory(code, address),
                Text(reader, "OprndDescription"),
                Text(reader, "OprndPowerUp"),
                Int(reader, "OprndEnablePowerUp") != 0));
        }

        return operands;
    }

    /// <summary>Wartości stałych projektu według kodu typu i numeru wiersza LdrOperands.</summary>
    internal static Dictionary<(int Code, int Address), long> BuildConstants(IReadOnlyList<OperandInfo> operandRows)
    {
        var constants = new Dictionary<(int Code, int Address), long>();
        foreach (var row in operandRows.Where(r => VisiLogicOperandCodes.IsConstant(r.TypeCode) && r.TypeCode != VisiLogicOperandCodes.FloatConstant))
        {
            if (VisiLogicOperandCodes.TryParsePowerUp(row.PowerUpRaw, out var value))
            {
                constants[(row.TypeCode, row.Address)] = value;
            }
        }

        // Stała zmiennoprzecinkowa w miejscu oczekującym liczby całkowitej (np. limit wpisu) daje część całkowitą.
        foreach (var (key, value) in BuildFloatConstants(operandRows))
        {
            constants[key] = (long)Math.Clamp(value, long.MinValue, long.MaxValue);
        }

        return constants;
    }

    /// <summary>Wartości stałych zmiennoprzecinkowych; wartości niebędące liczbą skończoną są pomijane.</summary>
    internal static Dictionary<(int Code, int Address), double> BuildFloatConstants(IReadOnlyList<OperandInfo> operandRows)
    {
        var constants = new Dictionary<(int Code, int Address), double>();
        foreach (var row in operandRows.Where(r => r.TypeCode == VisiLogicOperandCodes.FloatConstant))
        {
            if (VisiLogicOperandCodes.TryParsePowerUp(row.PowerUpRaw, out var raw)
                && VisiLogicOperandCodes.DecodeFloatConstant(raw) is var value
                && double.IsFinite(value))
            {
                constants[(row.TypeCode, row.Address)] = value;
            }
        }

        return constants;
    }

    /// <summary>Uzupełnia limity wpisu o wartości stałych; granice będące operandami pozostają bez zmian.</summary>
    internal static HmiElementStyle? ResolveLimits(HmiElementStyle? style, Dictionary<(int Code, int Address), long> constants)
    {
        return style?.EntryLimits is { } limits
            ? style with { EntryLimits = new HmiEntryLimits(Resolve(limits.Minimum), Resolve(limits.Maximum)) }
            : style;

        HmiLimit Resolve(HmiLimit limit) =>
            VisiLogicOperandCodes.IsConstant(limit.TypeCode) && constants.TryGetValue((limit.TypeCode, limit.Address), out var value)
                ? limit with { ConstantValue = value }
                : limit;
    }

    private static List<LadderSubroutine> ReadLadder(
        OleDbConnection connection,
        Dictionary<(int Code, int Address), long> constants,
        Dictionary<(int Code, int Address), double> floatConstants,
        List<string> warnings)
    {
        var functions = new List<(int Id, string Name)>();
        using (var reader = Execute(connection, "SELECT FuncID, FuncName FROM LdrFunctions ORDER BY FuncID"))
        {
            while (reader.Read())
            {
                functions.Add((Int(reader, "FuncID"), Text(reader, "FuncName")));
            }
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Kolumny etykiety i parametrów binarnych nie występują w starszych bazach; brak oznacza wartość pustą.
        var stripColumns = ColumnNames(connection, "LdrStrips");
        var strips = new List<(int StripId, int FuncId, int Sequence, string Comment, bool IsReturn, string Label)>();
        using (var reader = Execute(
            connection,
            $"SELECT StripID, FuncID, SeqNum, Comment, IsReturnStrip, {ColumnOr(stripColumns, "LblName", "NULL")} FROM LdrStrips ORDER BY FuncID, SeqNum"))
        {
            while (reader.Read())
            {
                strips.Add((Int(reader, "StripID"), Int(reader, "FuncID"), Int(reader, "SeqNum"), Text(reader, "Comment"), Int(reader, "IsReturnStrip") != 0, Text(reader, "LblName")));
            }
        }

        var operandsByElement = new Dictionary<int, List<ElementOperand>>();
        var unresolvedConstants = 0;
        var unknownCodes = new SortedSet<int>();
        using (var reader = Execute(connection, "SELECT ElmntID, Elmnt_Oprnd_Type, Elmnt_Oprnd_Adrs, OprndOutIdx, OprndInIdx FROM LdrElmsOprs ORDER BY ElmntID, OprndOutIdx, OprndInIdx"))
        {
            while (reader.Read())
            {
                var code = Int(reader, "Elmnt_Oprnd_Type");
                var address = Int(reader, "Elmnt_Oprnd_Adrs");
                var kind = VisiLogicOperandCodes.Classify(code);
                long? constant = kind switch
                {
                    ElementOperandKind.HmiPage or ElementOperandKind.Subroutine or ElementOperandKind.Label => address,
                    ElementOperandKind.Constant when constants.TryGetValue((code, address), out var value) => value,
                    _ => null,
                };

                if (kind == ElementOperandKind.Constant && constant is null)
                {
                    unresolvedConstants++;
                }
                else if (kind == ElementOperandKind.Unknown)
                {
                    unknownCodes.Add(code);
                }

                var elementId = Int(reader, "ElmntID");
                if (!operandsByElement.TryGetValue(elementId, out var list))
                {
                    operandsByElement[elementId] = list = [];
                }

                list.Add(new ElementOperand(code, address, Int(reader, "OprndOutIdx"), Int(reader, "OprndInIdx"), kind, ToMemory(code, address), constant)
                {
                    FloatValue = floatConstants.TryGetValue((code, address), out var real) ? real : null,
                });
            }
        }

        var elementsByStrip = new Dictionary<int, List<LadderElement>>();
        var elementColumns = ColumnNames(connection, "LdrElements");
        using (var reader = Execute(
            connection,
            $"SELECT ElmntID, StripID, ElmntType, Xs, Ys, Dx, Dy, MoreParamsStr, MoreParamsLng, {ColumnOr(elementColumns, "MoreParamsBin", "NULL")} FROM LdrElements ORDER BY StripID, Ys, Xs"))
        {
            while (reader.Read())
            {
                var elementId = Int(reader, "ElmntID");
                var stripId = Int(reader, "StripID");
                if (!elementsByStrip.TryGetValue(stripId, out var list))
                {
                    elementsByStrip[stripId] = list = [];
                }

                list.Add(new LadderElement(
                    elementId,
                    Int(reader, "ElmntType"),
                    Int(reader, "Xs"),
                    Int(reader, "Ys"),
                    Int(reader, "Dx"),
                    Int(reader, "Dy"),
                    Text(reader, "MoreParamsStr"),
                    Int(reader, "MoreParamsLng"),
                    operandsByElement.TryGetValue(elementId, out var ops) ? ops : [])
                {
                    MoreParams = Bytes(reader, "MoreParamsBin"),
                });
            }
        }

        var knownFunctions = functions.Select(f => f.Id).ToHashSet();
        var orphanStrips = strips.Count(s => !knownFunctions.Contains(s.FuncId));
        var knownStrips = strips.Select(s => s.StripId).ToHashSet();
        var orphanElements = elementsByStrip.Where(p => !knownStrips.Contains(p.Key)).Sum(p => p.Value.Count);

        if (unresolvedConstants > 0)
        {
            warnings.Add($"LdrElmsOprs: {unresolvedConstants} stałych bez wartości w LdrOperands.");
        }

        if (unknownCodes.Count > 0)
        {
            warnings.Add($"LdrElmsOprs: nieznane kody typów operandów: {string.Join(", ", unknownCodes)}.");
        }

        if (orphanStrips > 0 || orphanElements > 0)
        {
            warnings.Add($"LAD: {orphanStrips} rungów bez podprogramu, {orphanElements} elementów bez rungu (pominięte).");
        }

        return functions
            .Select(f => new LadderSubroutine(
                f.Id,
                f.Name,
                strips
                    .Where(s => s.FuncId == f.Id)
                    .Select(s => new LadderRung(
                        s.StripId,
                        s.Sequence,
                        s.Comment,
                        s.IsReturn,
                        elementsByStrip.TryGetValue(s.StripId, out var elements) ? elements : [])
                    {
                        Label = s.Label,
                    })
                    .ToList()))
            .ToList();
    }

    private static List<HmiDisplay> ReadDisplays(
        OleDbConnection connection, Dictionary<(int Code, int Address), long> constants, List<string> warnings)
    {
        // [ARCHITEKTURA I ADR]
        // HMI_Operands i HMIJumps czytamy osobno: brak którejś z nich (starszy format, eksport .vld) daje ostrzeżenie,
        // a ekrany nadal się wczytują — dotyk wtedy jako MB z HMI_Elements, bez skoków ekranów.
        var elementOperands = TryRead(
            warnings, "HMI_Operands", () => ReadElementOperands(connection), new Dictionary<(int ElementId, int Purpose), (int Type, int Address)>());
        var jumpsByDisplay = TryRead(warnings, "HMIJumps", () => ReadJumps(connection), new Dictionary<int, List<HmiJump>>());

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Projekty paneli monochromatycznych i starszych wersji VisiLogic nie mają części kolumn; brakującą zastępuje
        // stała, żeby ekrany wczytały się mimo starszego układu tabel.
        var elementColumns = ColumnNames(connection, "HMI_Elements");
        var pageColumns = ColumnNames(connection, "Pages");

        var elementsByDisplay = new Dictionary<int, List<HmiElement>>();
        using (var reader = Execute(
            connection,
            "SELECT ID, DisplayID, Type, VarType, Text, Xs, Ys, Dx, Dy, ColorBack, ColorFore, VarOprndType, VarOprndAddr, " +
            "TouchOprndAddr, VarKeyPadEntry, " +
            ColumnOr(elementColumns, "VisibleOpAddr", "-1") + ", " +
            ColumnOr(elementColumns, "HatchStyle", "0") + ", " +
            ColumnOr(elementColumns, "Alignment", "-1") + ", " +
            ColumnOr(elementColumns, "FontNumber", "0") + ", " +
            ColumnOr(elementColumns, "Binary", "NULL") +
            " FROM HMI_Elements ORDER BY DisplayID, ID"))
        {
            while (reader.Read())
            {
                var displayId = Int(reader, "DisplayID");
                if (!elementsByDisplay.TryGetValue(displayId, out var list))
                {
                    elementsByDisplay[displayId] = list = [];
                }

                var elementId = Int(reader, "ID");

                // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
                // HMI_Operands ma pierwszeństwo: podaje typ operandu, a adres uzupełnia brak w HMI_Elements.
                var (touchType, touchAddress) = elementOperands.TryGetValue((elementId, TouchPurpose), out var touch)
                    ? touch
                    : (HmiElement.DefaultTouchOperandType, Int(reader, "TouchOprndAddr", -1));
                var (visibleType, visibleAddress) = elementOperands.TryGetValue((elementId, VisibilityPurpose), out var visible)
                    ? visible
                    : (HmiElement.DefaultVisibleOperandType, Int(reader, "VisibleOpAddr", -1));

                list.Add(new HmiElement(
                    elementId,
                    Int(reader, "Type", 1),
                    Int(reader, "VarType"),
                    Text(reader, "Text"),
                    Int(reader, "Xs"),
                    Int(reader, "Ys"),
                    Int(reader, "Dx"),
                    Int(reader, "Dy"),
                    Int(reader, "ColorBack", -1),
                    Int(reader, "ColorFore", -1),
                    Int(reader, "VarOprndType"),
                    Int(reader, "VarOprndAddr"),
                    touchType,
                    touchAddress,
                    visibleAddress,
                    Int(reader, "VarKeyPadEntry") != 0,
                    Int(reader, "HatchStyle"),
                    ResolveLimits(HmiPropertyBag.TryParse(Bytes(reader, "Binary")), constants),
                    visibleType,
                    Int(reader, "Alignment", -1),
                    Int(reader, "FontNumber")));
            }
        }

        var displays = new List<HmiDisplay>();
        using (var reader = Execute(
            connection,
            "SELECT Id, Description, " +
            ColumnOr(pageColumns, "ColorBack", "-1") + ", " +
            ColumnOr(pageColumns, "GUID", "0") +
            " FROM Pages ORDER BY Id"))
        {
            while (reader.Read())
            {
                var id = Int(reader, "Id");
                displays.Add(new HmiDisplay(
                    id,
                    Text(reader, "Description"),
                    Int(reader, "ColorBack", -1),
                    elementsByDisplay.TryGetValue(id, out var elements) ? elements : [],
                    jumpsByDisplay.TryGetValue(id, out var jumps) ? jumps : [],
                    Int(reader, "GUID")));
            }
        }

        return displays;
    }

    private static List<HmiTrend> ReadTrends(OleDbConnection connection)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Trendy mają tylko kolorowe panele; projekt bez tych tabel jest poprawny, więc bez ostrzeżenia.
        // Kolumna CurveLinkOpAddess ma literówkę w samej bazie VisiLogic.
        var trendColumns = ColumnNames(connection, "Trends");
        var curveColumns = ColumnNames(connection, "Curves");
        if (!trendColumns.Contains("TrendID") || !curveColumns.Contains("CurveID") || !curveColumns.Contains("CurveLinkOpAddess"))
        {
            return [];
        }

        var curvesByTrend = new Dictionary<int, List<HmiTrendCurve>>();
        using (var reader = Execute(
            connection,
            "SELECT [CurveID], [CurveLinkOpAddess], " +
            ColumnOr(curveColumns, "MinValue", "0") + ", " +
            ColumnOr(curveColumns, "MaxValue", "0") + ", " +
            ColumnOr(curveColumns, "MinOprndType", "0") + ", " +
            ColumnOr(curveColumns, "MaxOprndType", "0") + ", " +
            ColumnOr(curveColumns, "Name", "''") + ", " +
            ColumnOr(curveColumns, "DefaultColor", "-1") +
            " FROM Curves ORDER BY [CurveID]"))
        {
            while (reader.Read())
            {
                var id = Int(reader, "CurveID");
                var trendId = HmiTrend.TrendOf(id);
                if (!curvesByTrend.TryGetValue(trendId, out var list))
                {
                    curvesByTrend[trendId] = list = [];
                }

                list.Add(new HmiTrendCurve(
                    id,
                    Int(reader, "CurveLinkOpAddess", -1),
                    CurveLimit(Int(reader, "MinOprndType"), Int(reader, "MinValue")),
                    CurveLimit(Int(reader, "MaxOprndType"), Int(reader, "MaxValue")),
                    Text(reader, "Name"),
                    Int(reader, "DefaultColor", -1)));
            }
        }

        var trends = new List<HmiTrend>();
        using (var reader = Execute(
            connection,
            "SELECT [TrendID], " +
            ColumnOr(trendColumns, "SamplingInterval", "10") + ", " +
            ColumnOr(trendColumns, "HistoryPoints", "0") + ", " +
            ColumnOr(trendColumns, "EraseHistoryOpAddress", "-1") + ", " +
            ColumnOr(trendColumns, "Name", "''") +
            " FROM Trends ORDER BY [TrendID]"))
        {
            while (reader.Read())
            {
                var id = Int(reader, "TrendID");
                trends.Add(new HmiTrend(
                    id,
                    Text(reader, "Name"),
                    TimeSpan.FromMilliseconds(TrendIntervalUnitMs * (double)Math.Max(Int(reader, "SamplingInterval", 1), 1)),
                    Int(reader, "HistoryPoints"),
                    Int(reader, "EraseHistoryOpAddress", -1),
                    curvesByTrend.TryGetValue(id, out var curves) ? curves : []));
            }
        }

        return trends;
    }

    // Trends.SamplingInterval jest zapisany w dziesiątych częściach sekundy.
    private const int TrendIntervalUnitMs = 100;

    /// <summary>Granica osi krzywej: liczba wprost, a przy operandzie w pamięci jego adres.</summary>
    internal static HmiLimit CurveLimit(int typeCode, int value) =>
        VisiLogicOperandCodes.TryGetOperandType(typeCode, out _)
            ? new HmiLimit(typeCode, value)
            : new HmiLimit(typeCode, 0, value);

    private static byte[] ReadPalette(OleDbConnection connection)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Panel monochromatyczny nie ma tabeli palet; to poprawny projekt, więc bez ostrzeżenia.
        if (ColumnNames(connection, "HMI_Palettes").Count == 0)
        {
            return [];
        }

        using var reader = Execute(connection, "SELECT [Palette] FROM HMI_Palettes ORDER BY ID");
        return reader.Read() ? Bytes(reader, "Palette") : [];
    }

    private static Dictionary<int, HmiFont> ReadFonts(OleDbConnection connection)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Brak tabeli czcionek (starszy format) to poprawny projekt: widok użyje wtedy czcionki domyślnej.
        var fonts = new Dictionary<int, HmiFont>();
        var columns = ColumnNames(connection, "tblFonts");
        if (!columns.Contains("FontCRC") || !columns.Contains("Height") || !columns.Contains("FaceName"))
        {
            return fonts;
        }

        using var reader = Execute(
            connection,
            $"SELECT [FontCRC], [Height], [FaceName], {ColumnOr(columns, "Weight", "400")}, {ColumnOr(columns, "Italic", "0")} FROM tblFonts");
        while (reader.Read())
        {
            if (HmiFont.Create(Bytes(reader, "FaceName"), Int(reader, "Height"), Int(reader, "Weight", 400), Int(reader, "Italic") != 0) is { } font)
            {
                fonts.TryAdd(Int(reader, "FontCRC"), font);
            }
        }

        return fonts;
    }

    private static HashSet<string> ColumnNames(OleDbConnection connection, string table) =>
        ReadColumns(connection, table).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string ColumnOr(HashSet<string> columns, string column, string fallback) =>
        columns.Contains(column) ? $"[{column}]" : $"{fallback} AS [{column}]";

    // Role operandu elementu HMI (HMI_Operands.OprndPurpose).
    private const int TouchPurpose = 2;
    private const int VisibilityPurpose = 5;

    private static Dictionary<(int ElementId, int Purpose), (int Type, int Address)> ReadElementOperands(OleDbConnection connection)
    {
        var links = new Dictionary<(int ElementId, int Purpose), (int Type, int Address)>();
        using var reader = Execute(connection, "SELECT ElementID, OprndType, OprndAddr, OprndPurpose FROM HMI_Operands");
        while (reader.Read())
        {
            var address = Int(reader, "OprndAddr", -1);
            var purpose = Int(reader, "OprndPurpose");
            if (purpose is TouchPurpose or VisibilityPurpose && address >= 0)
            {
                links.TryAdd((Int(reader, "ElementID"), purpose), (Int(reader, "OprndType", HmiElement.DefaultTouchOperandType), address));
            }
        }

        return links;
    }

    private static Dictionary<int, List<HmiJump>> ReadJumps(OleDbConnection connection)
    {
        var jumps = new Dictionary<int, List<HmiJump>>();
        using var reader = Execute(
            connection,
            "SELECT PageNum, JumpType, JumpOpType, JumpOpAddress, DispOpType, DispOpAddress FROM HMIJumps ORDER BY PageNum, JumpType");
        while (reader.Read())
        {
            var displayId = Int(reader, "PageNum");
            if (!jumps.TryGetValue(displayId, out var list))
            {
                jumps[displayId] = list = [];
            }

            list.Add(new HmiJump(
                displayId,
                Int(reader, "JumpType"),
                Int(reader, "JumpOpType"),
                Int(reader, "JumpOpAddress", -1),
                Int(reader, "DispOpType"),
                Int(reader, "DispOpAddress", -1)));
        }

        return jumps;
    }

    private static OleDbDataReader Execute(OleDbConnection connection, string sql)
    {
        // [OSTRZEŻENIA I KONSEKWENCJE]
        // Zapytania składają się wyłącznie ze stałych w kodzie (także nazwy kolumn opcjonalnych), więc nie ma ryzyka SQL Injection.
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private static OperandAddress? ToMemory(int code, int address) =>
        VisiLogicOperandCodes.TryGetOperandType(code, out var type) && address >= 0 ? new OperandAddress(type, address) : null;

    private static int Int(OleDbDataReader record, string column, int fallback = 0)
    {
        var value = record[column];
        return value is DBNull ? fallback : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static byte[] Bytes(OleDbDataReader record, string column) => record[column] as byte[] ?? [];

    private static string Text(OleDbDataReader record, string column)
    {
        var value = record[column];
        return value is DBNull
            ? string.Empty
            : (Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
    }
}
