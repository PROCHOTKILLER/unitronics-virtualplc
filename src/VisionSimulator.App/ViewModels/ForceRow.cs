using CommunityToolkit.Mvvm.ComponentModel;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.App.ViewModels;

/// <summary>Row of the force table: bit, description, forced value and state in memory.</summary>
public sealed partial class ForceRow : ObservableObject
{
    public ForceRow(OperandAddress address, string description, bool forcedValue)
    {
        Address = address;
        Description = description;
        _forcedValue = forcedValue;
    }

    public OperandAddress Address { get; }

    public string AddressText => Address.ToString();

    public string Description { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ForcedText))]
    private bool _forcedValue;

    /// <summary>Bit state in memory after the last scan (in STOP it can differ from the force).</summary>
    [ObservableProperty]
    private string _memoryValue = "…";

    public string ForcedText => ForcedValue ? "1" : "0";
}
