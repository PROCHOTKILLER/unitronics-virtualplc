using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Pcom;

namespace VisionSimulator.Tests;

public sealed class PcomControllerCommandTests
{
    private static readonly DateTime Start = new(2026, 11, 29, 0, 8, 28);

    private readonly PlcMemory _memory = new(PlcMemoryLayout.V350);
    private readonly PlcClock _clock = new(new TestTimeProvider(Start));

    [Fact]
    public void LongCommands_EchoTwoLetters()
    {
        var handler = CreateHandler();

        Assert.Equal(Response("00SN"), Send(handler, "SNL", "000201" + "FFFFFFFE"));
        Assert.Equal(Response("00RNFFFFFFFE"), Send(handler, "RNL", "000201"));
    }

    [Theory]
    [InlineData("CCR")]
    [InlineData("CCS")]
    [InlineData("CCE")]
    [InlineData("CCI")]
    public void ControlCommands_EchoTwoLetters(string command)
    {
        Assert.Equal(Response("00CC"), Send(CreateHandler(), command, string.Empty));
    }

    [Fact]
    public void FloatCommands_SwapWords_ButRawAccessDoesNot()
    {
        var handler = CreateHandler();
        _memory.SetFloat(0, 12345.67f);

        Assert.Equal(Response("00RNE6AE4640"), Send(handler, "RNF", "000001"));
        Assert.Equal(Response("00RO4640E6AE"), Send(handler, "RO", "0E000001"));
        Assert.Equal(Response("00SN"), Send(handler, "SNF", "000101" + "E6AE4640"));
        Assert.Equal(12345.67f, _memory.GetFloat(1));
    }

    [Fact]
    public void UnitId_IsKeptInSystemInteger8()
    {
        var handler = CreateHandler();
        Assert.Equal(Response("00UG01"), Send(handler, "UG", string.Empty));

        Assert.Equal(Response("00US"), Send(handler, "US", "1F"));

        Assert.Equal(31, _memory.GetNumber(new OperandAddress(OperandType.SI, 8)));
        Assert.Equal(Response("00UG1F"), Send(handler, "UG", string.Empty));
    }

    [Theory]
    [InlineData("UG", "01")]
    [InlineData("US", "")]
    [InlineData("US", "1")]
    [InlineData("US", "00")]
    [InlineData("US", "80")]
    [InlineData("US", "0G")]
    public void UnitId_WrongRequest_IsRejected(string command, string data)
    {
        Assert.StartsWith("/E", Send(CreateHandler(), command, data), StringComparison.Ordinal);

        Assert.Equal(1, _memory.GetNumber(new OperandAddress(OperandType.SI, 8)));
    }

    [Fact]
    public void TimerReads_ReturnBitsCurrentAndPreset()
    {
        var handler = CreateHandler();
        var first = _memory.GetTimer(2);
        first.Preset = 1000;
        first.Current = 250;
        first.Output = true;
        var second = _memory.GetTimer(3);
        second.Preset = 70000;
        second.Current = 5;

        Assert.Equal(Response("00RT10"), Send(handler, "RT", "000202"));
        Assert.Equal(Response("00GT000000FA00000005"), Send(handler, "GT", "000202"));
        Assert.Equal(Response("00GP000003E800011170"), Send(handler, "GP", "000202"));
    }

    [Fact]
    public void CounterReads_ReturnBitsCurrentAndPreset()
    {
        var handler = CreateHandler();
        var first = _memory.GetCounter(1);
        first.Preset = 10;
        first.Current = 3;
        var second = _memory.GetCounter(2);
        second.Preset = 300;
        second.Current = 301;
        second.Output = true;

        Assert.Equal(Response("00RM01"), Send(handler, "RM", "000102"));
        Assert.Equal(Response("00GX0003012D"), Send(handler, "GX", "000102"));
        Assert.Equal(Response("00GY000A012C"), Send(handler, "GY", "000102"));
    }

    [Theory]
    [InlineData("RT", "017F02")]
    [InlineData("GT", "018001")]
    [InlineData("GP", "018001")]
    [InlineData("RM", "001F02")]
    [InlineData("GX", "002001")]
    [InlineData("GY", "002001")]
    public void TimerCounterReads_OutsideLayout_ReturnAddressError(string command, string data)
    {
        Assert.Equal(PcomAsciiCodec.BuildError("00", PcomErrorCode.AddressOutOfRange), Send(CreateHandler(), command, data));
    }

    [Fact]
    public void ReadClock_ReturnsAllFields()
    {
        Assert.Equal(Response("00RC28080001291126"), Send(CreateHandler(), "RC", string.Empty));
    }

    [Fact]
    public void SetClock_ChangesClock_AndDerivesDayOfWeek()
    {
        var handler = CreateHandler();

        Assert.Equal(Response("00SC"), Send(handler, "SC", "15301402050327"));
        Assert.Equal(new DateTime(2027, 3, 5, 14, 30, 15), _clock.Now);
        Assert.Equal(Response("00RC15301406050327"), Send(handler, "RC", string.Empty));
    }

    [Theory]
    [InlineData("00000001011326")]
    [InlineData("00000001300226")]
    [InlineData("00000000010126")]
    [InlineData("00000008010126")]
    [InlineData("0000000101012A")]
    [InlineData("000000010101")]
    [InlineData("00002401010126")]
    public void SetClock_InvalidData_LeavesClockUnchanged(string data)
    {
        Assert.Equal(PcomAsciiCodec.BuildError("00", PcomErrorCode.BadParameters), Send(CreateHandler(), "SC", data));
        Assert.Equal(Start, _clock.Now);
    }

    [Fact]
    public void ReadClock_WithData_ReturnsParameterError()
    {
        Assert.Equal(PcomAsciiCodec.BuildError("00", PcomErrorCode.BadParameters), Send(CreateHandler(), "RC", "00"));
    }

    [Theory]
    [InlineData("CCE", "", "00CC")]
    [InlineData("ST", "03", "00ST03")]
    public void RestartCommands_RaiseRestart(string command, string data, string expectedBody)
    {
        var handler = CreateHandler();
        PcomControlCommand? received = null;
        handler.ControlRequested += (_, value) => received = value;

        var response = Send(handler, command, data);

        Assert.Equal(PcomControlCommand.Restart, received);
        Assert.Equal(Response(expectedBody), response);
    }

    private static string Send(PcomAsciiCommandHandler handler, string command, string data) =>
        handler.Handle(PcomAsciiCodec.BuildRequest("00", command, data));

    private static string Response(string body) => "/A" + body + PcomAsciiCodec.Checksum(body) + "\r";

    private PcomAsciiCommandHandler CreateHandler() => new(_memory, null, _clock);
}
