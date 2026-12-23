using System.Data;
using System.Data.OleDb;
using System.Globalization;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>Reads a VisiLogic project from a Jet 4.0 database (x86: Jet provider, x64: ACE provider).</summary>
public sealed class VisiLogicProjectReader : IProjectReader
{
    /// <summary>Tables that the simulator reads; the others go to the warnings and the schema export.</summary>
    public static readonly IReadOnlySet<string> ReadTables = new HashSet<string>(
        ["HW_Elements", "HW_Elements_Operands", "LdrOperands", "LdrFunctions", "LdrStrips", "LdrElements", "LdrElmsOprs", "Pages", "HMI_Elements", "HMI_Operands", "HMIJumps", "HMI_Palettes", "tblFonts", "Trends", "Curves", DataTablesTable],
        StringComparer.OrdinalIgnoreCase);

    private const string DataTablesTable = "PLC_DB_Blocks";

    // Rows of PLC_DB_Blocks: the table definitions and the values of all cells.
    private const int DefinitionsKey = 1;
    private const int CellsKey = 2;

    private readonly VisiLogicDatabaseOptions _options;

    public VisiLogicProjectReader(VisiLogicDatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public Task<VisiLogicProject> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // [ARCHITECTURE AND ADR]
        // The OLE DB provider has no real asynchronous API; the read runs on a pool thread,
        // so that the UI is not blocked. Cancellation is checked between tables.
        return Task.Run(() => Read(path, cancellationToken), cancellationToken);
    }

    private VisiLogicProject Read(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(CoreText.Project_FileMissing, path);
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
        var dataTables = TryRead(warnings, DataTablesTable, () => ReadDataTables(connection, warnings), DataTableSet.Empty);
        cancellationToken.ThrowIfCancellationRequested();

        var schema = TryRead(warnings, CoreText.Project_DatabaseSchema, () => ReadSchema(connection), []);
        var unread = schema.Where(t => !t.IsReadBySimulator).Select(t => t.Name).ToList();
        if (unread.Count > 0)
        {
            warnings.Add(TextFormat.Format(CoreText.Project_UnsupportedTables, unread.Count, string.Join(", ", unread)));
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
            DataTables = dataTables,
        };
    }

    private static DataTableSet ReadDataTables(OleDbConnection connection, List<string> warnings)
    {
        // A missing table (older format, exported subroutine) is a valid project without Data Tables.
        var columns = ColumnNames(connection, DataTablesTable);
        if (!columns.Contains("Key") || !columns.Contains("DB_Block"))
        {
            return DataTableSet.Empty;
        }

        byte[] definitions = [];
        byte[] cells = [];
        using (var reader = Execute(connection, $"SELECT [Key], [DB_Block] FROM {DataTablesTable}"))
        {
            while (reader.Read())
            {
                switch (Int(reader, "Key"))
                {
                    case DefinitionsKey:
                        definitions = Bytes(reader, "DB_Block");
                        break;
                    case CellsKey:
                        cells = Bytes(reader, "DB_Block");
                        break;
                }
            }
        }

        if (definitions.Length == 0)
        {
            return DataTableSet.Empty;
        }

        try
        {
            var tables = DataTableBlock.Read(definitions, cells, out var cellsMatch);
            if (!cellsMatch)
            {
                warnings.Add(CoreText.Project_DataTablesCells);
            }

            return tables;
        }
        catch (InvalidDataException ex)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Unreadable tables do not stop the rest of the project; blocks that use them are reported as anomalies.
            warnings.Add(ex.Message);
            return DataTableSet.Empty;
        }
    }

    private static List<DatabaseTable> ReadSchema(OleDbConnection connection)
    {
        // [INTENT AND RATIONALE]
        // The schema (table and column names, types, row counts) lets us recognize undocumented VisiLogic tables
        // without exporting values from the customer project.
        var tables = new List<DatabaseTable>();
        using var tableInfo = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, [null, null, null, "TABLE"]);
        if (tableInfo is null)
        {
            return tables;
        }

        foreach (DataRow row in tableInfo.Rows)
        {
            var name = Convert.ToString(row["TABLE_NAME"], CultureInfo.InvariantCulture) ?? string.Empty;

            // [ERROR HANDLING AND EDGE CASES]
            // The name goes into SQL in [ ] brackets; Jet has no escape sequence for ']', so such a table is skipped.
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
        Justification = "The table name comes from the database schema, not from the user; names with ']' are rejected in ReadSchema.")]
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
            // [ERROR HANDLING AND EDGE CASES]
            // A table without read permission or linked externally: the schema stays, the row count is unknown.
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
            // [ERROR HANDLING AND EDGE CASES]
            // A .vlx file (a subroutine alone) has no hardware or display tables; a missing table is a warning, not an error.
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

    // HW_Elements row kind (GeneralType): 1 = unit, 2 = its built-in I/O or a snap-in, 3 = module on the rail.
    private const int ControllerGeneralType = 1;

    /// <summary>Separates the central unit from the I/O modules.</summary>
    internal static (string Controller, IReadOnlyList<HardwareModule> Modules) SplitHardware(
        IReadOnlyList<(int GeneralType, HardwareModule Module)> elements)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // Position -1 is held by the unit, its built-in I/O and a snap-in module, and the row order is arbitrary. The unit
        // is indicated by GeneralType; the position alone decides only when the project does not give the kind.
        var unit =
            elements.FirstOrDefault(e => e.GeneralType == ControllerGeneralType).Module
            ?? elements.FirstOrDefault(e => e.Module.Position == -1).Module;
        if (unit is null)
        {
            return (string.Empty, elements.Select(e => e.Module).OrderBy(m => m.Position).ToList());
        }

        // Built-in I/O extends the unit name to the full model ("V350-35" and "V350-35-R34"), so it is one device.
        // A snap-in has a name of another family ("V200-18-E2B") and stays on the module list.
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
        // [ERROR HANDLING AND EDGE CASES]
        // The network and units columns are not present in every version of the project format; without them the
        // operand is local and the analog input works in normal mode.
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
            warnings.Add(TextFormat.Format(CoreText.Project_SkippedIo, skipped.Count, string.Join("; ", skipped)));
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

    /// <summary>Project constant values by type code and LdrOperands row number.</summary>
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

        // A floating-point constant in a place expecting an integer (e.g. an entry limit) gives the integer part.
        foreach (var (key, value) in BuildFloatConstants(operandRows))
        {
            constants[key] = (long)Math.Clamp(value, long.MinValue, long.MaxValue);
        }

        return constants;
    }

    /// <summary>Floating-point constant values; values that are not finite numbers are skipped.</summary>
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

    /// <summary>Fills entry limits with constant values; limits that are operands stay unchanged.</summary>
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

        // [ERROR HANDLING AND EDGE CASES]
        // The label and binary parameter columns are not present in older databases; a missing one means an empty value.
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
            warnings.Add(TextFormat.Format(CoreText.Project_UnresolvedConstants, unresolvedConstants));
        }

        if (unknownCodes.Count > 0)
        {
            warnings.Add(TextFormat.Format(CoreText.Project_UnknownOperandCodes, string.Join(", ", unknownCodes)));
        }

        if (orphanStrips > 0 || orphanElements > 0)
        {
            warnings.Add(TextFormat.Format(CoreText.Project_Orphans, orphanStrips, orphanElements));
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
        // [ARCHITECTURE AND ADR]
        // HMI_Operands and HMIJumps are read separately: a missing one (older format, .vld export) gives a warning,
        // and the displays still load — touch then as MB from HMI_Elements, without display jumps.
        var elementOperands = TryRead(
            warnings, "HMI_Operands", () => ReadElementOperands(connection), new Dictionary<(int ElementId, int Purpose), (int Type, int Address)>());
        var jumpsByDisplay = TryRead(warnings, "HMIJumps", () => ReadJumps(connection), new Dictionary<int, List<HmiJump>>());

        // [ERROR HANDLING AND EDGE CASES]
        // Projects of monochrome panels and older VisiLogic versions lack some columns; a missing one is replaced
        // by a constant, so that the displays load despite the older table layout.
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

                // [ERROR HANDLING AND EDGE CASES]
                // HMI_Operands takes precedence: it gives the operand type, and the address fills a gap in HMI_Elements.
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
        // [ERROR HANDLING AND EDGE CASES]
        // Only color panels have trends; a project without these tables is valid, so there is no warning.
        // The CurveLinkOpAddess column has a typo in the VisiLogic database itself.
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

    // Trends.SamplingInterval is stored in tenths of a second.
    private const int TrendIntervalUnitMs = 100;

    /// <summary>Curve axis limit: the number directly, or for an operand in memory its address.</summary>
    internal static HmiLimit CurveLimit(int typeCode, int value) =>
        VisiLogicOperandCodes.TryGetOperandType(typeCode, out _)
            ? new HmiLimit(typeCode, value)
            : new HmiLimit(typeCode, 0, value);

    private static byte[] ReadPalette(OleDbConnection connection)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // A monochrome panel has no palette table; it is a valid project, so there is no warning.
        if (ColumnNames(connection, "HMI_Palettes").Count == 0)
        {
            return [];
        }

        using var reader = Execute(connection, "SELECT [Palette] FROM HMI_Palettes ORDER BY ID");
        return reader.Read() ? Bytes(reader, "Palette") : [];
    }

    private static Dictionary<int, HmiFont> ReadFonts(OleDbConnection connection)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // A missing font table (older format) is a valid project: the view then uses the default font.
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

    // HMI element operand roles (HMI_Operands.OprndPurpose).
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
        // [WARNINGS AND CONSEQUENCES]
        // Queries are composed only of constants in code (including optional column names), so there is no SQL Injection risk.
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
