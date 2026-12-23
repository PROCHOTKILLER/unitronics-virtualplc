using CommunityToolkit.Mvvm.ComponentModel;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.App.ViewModels;

/// <summary>Row of the project operand table: address, description, places of use and current value.</summary>
public sealed partial class OperandRow : ObservableObject
{
    public OperandRow(OperandAddress address, string description, string usage, string usageDetails)
    {
        Address = address;
        Description = description;
        Usage = usage;
        UsageDetails = usageDetails;
    }

    public OperandAddress Address { get; }

    public string AddressText => Address.ToString();

    public string TypeText => Address.Type.ToString();

    public string Description { get; }

    /// <summary>Short summary of uses, for example "LAD 3 | HMI 2".</summary>
    public string Usage { get; }

    /// <summary>List of places of use shown in the tooltip.</summary>
    public string UsageDetails { get; }

    /// <summary>A bit can be toggled and forced.</summary>
    public bool IsBit => Address.Type.IsBit();

    /// <summary>A value can be written to a register (the scan updates timers and counters, so they are read-only).</summary>
    public bool IsWritable => !IsBit && !Address.Type.IsTimerOrCounter();

    [ObservableProperty]
    private string _value = "…";

    [ObservableProperty]
    private string _forceText = string.Empty;

    /// <summary>Text typed by the user to write a numeric value.</summary>
    [ObservableProperty]
    private string _input = string.Empty;

    /// <summary>Write message of this row.</summary>
    [ObservableProperty]
    private string _message = string.Empty;
}
