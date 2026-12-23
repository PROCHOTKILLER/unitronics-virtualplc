using System.Text.Json;
using System.Text.Json.Serialization;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Profile;

/// <summary>Loads a JSON profile, determines the memory layout and compiles the plant simulation with full validation.</summary>
/// <remarks>
/// [ERROR HANDLING AND EDGE CASES]
/// All profile errors are collected and reported together in one <see cref="InvalidDataException"/>, so that the user
/// fixes the file in one pass. Unknown JSON fields are an error (a typo in a field name must not pass silently).
/// </remarks>
public static class SimulatorProfileLoader
{
    public const long MaxFileBytes = 4L * 1024 * 1024;
    public const int MaxOperandCount = 65536;
    public const double MaxDelayMs = 24 * 60 * 60 * 1000.0;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };

    private static readonly Dictionary<string, PlcMemoryLayout> KnownModels = new(StringComparer.OrdinalIgnoreCase)
    {
        [PlcMemoryLayout.V350.Model] = PlcMemoryLayout.V350,
    };

    /// <summary>Reads the profile file (size limit <see cref="MaxFileBytes"/>).</summary>
    public static SimulatorProfile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException(TextFormat.Format(CoreText.Profile_FileMissing, path), path);
        }

        if (info.Length > MaxFileBytes)
        {
            throw new InvalidDataException(TextFormat.Format(CoreText.Profile_FileTooLarge, MaxFileBytes));
        }

        return Parse(File.ReadAllText(path));
    }

    /// <summary>Deserializes a profile from JSON text.</summary>
    public static SimulatorProfile Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            return JsonSerializer.Deserialize<SimulatorProfile>(json, JsonOptions)
                ?? throw new InvalidDataException(CoreText.Profile_Empty);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(TextFormat.Format(CoreText.Profile_InvalidJson, ex.Message), ex);
        }
    }

    /// <summary>Memory layout: the base model with the overrides from the profile.</summary>
    public static PlcMemoryLayout ResolveLayout(SimulatorProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var errors = new List<string>();
        var layout = ResolveLayout(profile, errors);
        ThrowIfAny(errors);
        return layout;
    }

    /// <summary>
    /// Compiles a profile. Addresses are checked against <paramref name="memoryLayout"/> (the memory layout actually
    /// running in the process); when null, against the layout determined from the profile.
    /// </summary>
    public static PlantModel Compile(SimulatorProfile profile, PlcMemoryLayout? memoryLayout = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var errors = new List<string>();
        var profileLayout = ResolveLayout(profile, errors);
        var capacity = new PlcMemory(memoryLayout ?? profileLayout);

        var initialValues = new List<InitialValue>();
        foreach (var (definition, index) in (profile.InitialValues ?? Array.Empty<InitialValueDefinition>()).Select((d, i) => (d, i)))
        {
            var where = $"initialValues[{index}]";
            if (definition is null)
            {
                errors.Add(TextFormat.Format(CoreText.Profile_EmptyEntry, where));
                continue;
            }

            if (TryAddress(definition.Address, $"{where}.address", capacity, errors, out var address))
            {
                if (address.Type.IsTimerOrCounter())
                {
                    errors.Add(TextFormat.Format(CoreText.Profile_TimerInitialValue, where, address));
                }
                else if (!double.IsFinite(definition.Value))
                {
                    errors.Add(TextFormat.Format(CoreText.Profile_NotFinite, $"{where}.value"));
                }
                else if (address.Type.IsBit() && definition.Value is not (0.0 or 1.0))
                {
                    errors.Add(TextFormat.Format(CoreText.Profile_BitValue, where, address));
                }
                else
                {
                    initialValues.Add(new InitialValue(address, definition.Value));
                }
            }
        }

        var feedback = new List<DigitalFeedback>();
        foreach (var (definition, index) in (profile.DigitalFeedback ?? Array.Empty<DigitalFeedbackDefinition>()).Select((d, i) => (d, i)))
        {
            var where = $"digitalFeedback[{index}]";
            if (definition is null)
            {
                errors.Add(TextFormat.Format(CoreText.Profile_EmptyEntry, where));
                continue;
            }

            var sourceOk = TryBit(definition.Source, $"{where}.source", capacity, errors, allowTimers: true, out var source);
            var targetOk = TryBit(definition.Target, $"{where}.target", capacity, errors, allowTimers: false, out var target);
            var onOk = TryDelay(definition.OnDelayMs, $"{where}.onDelayMs", errors, out var onDelay);
            var offOk = TryDelay(definition.OffDelayMs, $"{where}.offDelayMs", errors, out var offDelay);
            if (sourceOk && targetOk && onOk && offOk)
            {
                feedback.Add(new DigitalFeedback(source, target, onDelay, offDelay, definition.Invert));
            }
        }

        var analogs = new List<AnalogFollower>();
        foreach (var (definition, index) in (profile.AnalogFollowers ?? Array.Empty<AnalogFollowerDefinition>()).Select((d, i) => (d, i)))
        {
            var where = $"analogFollowers[{index}]";
            if (definition is null)
            {
                errors.Add(TextFormat.Format(CoreText.Profile_EmptyEntry, where));
                continue;
            }

            if (CompileAnalog(definition, where, capacity, errors) is { } analog)
            {
                analogs.Add(analog);
            }
        }

        ThrowIfAny(errors);
        return new PlantModel(
            profile.Name ?? string.Empty,
            profileLayout,
            initialValues,
            feedback,
            analogs);
    }

    private static AnalogFollower? CompileAnalog(AnalogFollowerDefinition definition, string where, PlcMemory capacity, List<string> errors)
    {
        var errorCount = errors.Count;
        var targetOk = TryRegister(definition.Target, $"{where}.target", capacity, errors, out var target);

        var hasBit = !string.IsNullOrWhiteSpace(definition.SourceBit);
        var hasRegister = !string.IsNullOrWhiteSpace(definition.SourceRegister);
        OperandAddress? sourceBit = null;
        OperandAddress? sourceRegister = null;
        if (hasBit == hasRegister)
        {
            errors.Add(TextFormat.Format(CoreText.Profile_OneSource, where));
        }
        else if (hasBit && TryBit(definition.SourceBit, $"{where}.sourceBit", capacity, errors, allowTimers: true, out var bit))
        {
            sourceBit = bit;
        }
        else if (hasRegister && TryRegister(definition.SourceRegister, $"{where}.sourceRegister", capacity, errors, out var register))
        {
            sourceRegister = register;
        }

        foreach (var (value, name) in new[]
                 {
                     (definition.OnValue, "onValue"), (definition.OffValue, "offValue"),
                     (definition.Gain, "gain"), (definition.Offset, "offset"),
                 })
        {
            if (!double.IsFinite(value))
            {
                errors.Add(TextFormat.Format(CoreText.Profile_NotFinite, $"{where}.{name}"));
            }
        }

        TryDelay(definition.TimeConstantMs, $"{where}.timeConstantMs", errors, out var timeConstant);

        var min = definition.Min ?? double.NegativeInfinity;
        var max = definition.Max ?? double.PositiveInfinity;
        if (double.IsNaN(min) || double.IsNaN(max) || min > max)
        {
            errors.Add(TextFormat.Format(CoreText.Profile_MinMax, where));
        }

        if (!targetOk || errors.Count != errorCount)
        {
            return null;
        }

        return new AnalogFollower(
            target,
            sourceBit,
            definition.OnValue,
            definition.OffValue,
            sourceRegister,
            definition.Gain,
            definition.Offset,
            timeConstant,
            min,
            max);
    }

    private static PlcMemoryLayout ResolveLayout(SimulatorProfile profile, List<string> errors)
    {
        var modelName = string.IsNullOrWhiteSpace(profile.Model) ? PlcMemoryLayout.V350.Model : profile.Model.Trim();
        if (!KnownModels.TryGetValue(modelName, out var layout))
        {
            errors.Add(TextFormat.Format(CoreText.Profile_UnknownModel, modelName, string.Join(", ", KnownModels.Keys)));
            layout = PlcMemoryLayout.V350;
        }

        if (profile.Memory is not { } memory)
        {
            return layout;
        }

        int Pick(int? value, int fallback, string name)
        {
            if (value is null)
            {
                return fallback;
            }

            if (value is < 0 or > MaxOperandCount)
            {
                errors.Add(TextFormat.Format(CoreText.Profile_Range, $"memory.{name}", MaxOperandCount));
                return fallback;
            }

            return value.Value;
        }

        return layout with
        {
            Inputs = Pick(memory.Inputs, layout.Inputs, "inputs"),
            Outputs = Pick(memory.Outputs, layout.Outputs, "outputs"),
            MemoryBits = Pick(memory.MemoryBits, layout.MemoryBits, "memoryBits"),
            SystemBits = Pick(memory.SystemBits, layout.SystemBits, "systemBits"),
            FastBits = Pick(memory.FastBits, layout.FastBits, "fastBits"),
            MemoryIntegers = Pick(memory.MemoryIntegers, layout.MemoryIntegers, "memoryIntegers"),
            SystemIntegers = Pick(memory.SystemIntegers, layout.SystemIntegers, "systemIntegers"),
            FastIntegers = Pick(memory.FastIntegers, layout.FastIntegers, "fastIntegers"),
            MemoryLongs = Pick(memory.MemoryLongs, layout.MemoryLongs, "memoryLongs"),
            SystemLongs = Pick(memory.SystemLongs, layout.SystemLongs, "systemLongs"),
            FastLongs = Pick(memory.FastLongs, layout.FastLongs, "fastLongs"),
            DoubleWords = Pick(memory.DoubleWords, layout.DoubleWords, "doubleWords"),
            SystemDoubleWords = Pick(memory.SystemDoubleWords, layout.SystemDoubleWords, "systemDoubleWords"),
            FastDoubleWords = Pick(memory.FastDoubleWords, layout.FastDoubleWords, "fastDoubleWords"),
            MemoryFloats = Pick(memory.MemoryFloats, layout.MemoryFloats, "memoryFloats"),
            Timers = Pick(memory.Timers, layout.Timers, "timers"),
            Counters = Pick(memory.Counters, layout.Counters, "counters"),
        };
    }

    private static bool TryAddress(string? text, string where, PlcMemory capacity, List<string> errors, out OperandAddress address)
    {
        if (!OperandAddress.TryParse(text, out address))
        {
            errors.Add(TextFormat.Format(CoreText.Profile_InvalidAddress, where, text));
            return false;
        }

        if (!capacity.Contains(address))
        {
            errors.Add(TextFormat.Format(CoreText.Profile_OutsideMemory, where, address, capacity.GetCapacity(address.Type) - 1));
            return false;
        }

        return true;
    }

    private static bool TryBit(string? text, string where, PlcMemory capacity, List<string> errors, bool allowTimers, out OperandAddress address)
    {
        if (!TryAddress(text, where, capacity, errors, out address))
        {
            return false;
        }

        // [INTENT AND RATIONALE]
        // A timer/counter bit may be a source (read), but only an ordinary bit may be a target; the T/C state belongs to the ladder.
        if (address.Type.IsBit() || (allowTimers && address.Type.IsTimerOrCounter()))
        {
            return true;
        }

        errors.Add(TextFormat.Format(CoreText.Profile_NotBit, where, address));
        return false;
    }

    private static bool TryRegister(string? text, string where, PlcMemory capacity, List<string> errors, out OperandAddress address)
    {
        if (!TryAddress(text, where, capacity, errors, out address))
        {
            return false;
        }

        if (address.Type.IsBit() || address.Type.IsTimerOrCounter())
        {
            errors.Add(TextFormat.Format(CoreText.Profile_NotRegister, where, address));
            return false;
        }

        return true;
    }

    private static bool TryDelay(double milliseconds, string where, List<string> errors, out TimeSpan delay)
    {
        delay = TimeSpan.Zero;
        if (!double.IsFinite(milliseconds) || milliseconds < 0 || milliseconds > MaxDelayMs)
        {
            errors.Add(TextFormat.Format(CoreText.Profile_RangeMs, where, MaxDelayMs));
            return false;
        }

        delay = TimeSpan.FromMilliseconds(milliseconds);
        return true;
    }

    private static void ThrowIfAny(List<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new InvalidDataException(CoreText.Profile_Errors + Environment.NewLine + string.Join(Environment.NewLine, errors.Select(e => "- " + e)));
        }
    }
}
