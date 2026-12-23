using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

/// <summary>Builders of synthetic LAD projects and a harness with the engine and interpreter for tests.</summary>
internal static class LadderTestKit
{
    public static ElementOperand Mem(OperandType type, int index) =>
        new(0, index, 0, 0, ElementOperandKind.Memory, new OperandAddress(type, index), null);

    public static ElementOperand Const(long value) =>
        new(0, (int)value, 0, 0, ElementOperandKind.Constant, null, value);

    public static ElementOperand Page(int id) =>
        new(0, id, 0, 0, ElementOperandKind.HmiPage, null, null);

    public static ElementOperand Sub(int id) =>
        new(0, id, 0, 0, ElementOperandKind.Subroutine, null, null);

    /// <summary>Element in the linear layout (all coordinates are zero).</summary>
    public static LadderElement Linear(int id, int type, params ElementOperand[] operands) =>
        new(id, type, 0, 0, 0, 0, string.Empty, 0, operands);

    public static LadderElement At(int id, int type, int xs, int ys, int dx, int dy, params ElementOperand[] operands) =>
        new(id, type, xs, ys, dx, dy, string.Empty, 0, operands);

    public static LadderRung Rung(params LadderElement[] elements) =>
        new(0, 0, string.Empty, false, elements);

    /// <summary>Rung with an identifier and a label — a jump target.</summary>
    public static LadderRung LabeledRung(int stripId, string label, params LadderElement[] elements) =>
        new(stripId, 0, string.Empty, false, elements) { Label = label };

    public static ElementOperand Label(int stripId) =>
        new(VisiLogicOperandCodes.Label, stripId, 0, 0, ElementOperandKind.Label, null, stripId);

    public static ElementOperand Real(double value) =>
        new(VisiLogicOperandCodes.FloatConstant, 0, 0, 0, ElementOperandKind.Constant, null, (long)value)
        {
            FloatValue = value,
        };

    /// <summary>Linear element with binary parameters (formula).</summary>
    public static LadderElement WithParams(int id, int type, byte[] moreParams, params ElementOperand[] operands) =>
        Linear(id, type, operands) with { MoreParams = moreParams };

    public static LadderSubroutine MainRoutine(params LadderRung[] rungs) => new(2, "Main Routine", rungs);

    public static VisiLogicProject Project(IReadOnlyList<LadderSubroutine> subroutines, IReadOnlyList<OperandInfo>? operands = null) =>
        new(string.Empty, "test", "V350", [], subroutines, operands ?? [], [], [], []);

    public static VisiLogicProject MainProject(params LadderRung[] rungs) => Project([MainRoutine(rungs)]);
}

/// <summary>Engine, V350 memory and LAD interpreter ready for step-by-step scanning.</summary>
internal sealed class LadderHarness
{
    public LadderHarness(VisiLogicProject project, ModbusProgramBus? modbus = null, ModbusSlaveLink? slaves = null)
    {
        Memory = new PlcMemory(PlcMemoryLayout.V350);
        Memory.DataTables.Load(project.DataTables);
        Hmi = new HmiState();
        Interpreter = new LadderInterpreter(Hmi, modbus, slaves);
        Interpreter.Load(project);
        Engine = new PlcEngine(Memory, [Interpreter]);
        Engine.Run();
    }

    public PlcMemory Memory { get; }

    public HmiState Hmi { get; }

    public LadderInterpreter Interpreter { get; }

    public PlcEngine Engine { get; }

    public void Scan(int milliseconds = 10) => Engine.Scan(TimeSpan.FromMilliseconds(milliseconds));

    public bool Bit(OperandType type, int index) => Memory.GetBit(new OperandAddress(type, index));

    public void SetBit(OperandType type, int index, bool value) => Memory.SetBit(new OperandAddress(type, index), value);

    public long Number(OperandType type, int index) => Memory.GetNumber(new OperandAddress(type, index));

    public void SetNumber(OperandType type, int index, long value) => Memory.SetNumber(new OperandAddress(type, index), value);
}
