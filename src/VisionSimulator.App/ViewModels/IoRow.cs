using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>Row of the input and output panel: I/O point, current value and control fields.</summary>
public sealed partial class IoRow : ObservableObject
{
    private readonly Action<IoRow, long> _setValue;
    private long _raw;
    private bool _hasValue;
    private bool _isApplying;

    [ObservableProperty]
    private int _resolution;

    [ObservableProperty]
    private bool _isOn;

    [ObservableProperty]
    private string _valueText = "…";

    [ObservableProperty]
    private string _engineeringText = string.Empty;

    [ObservableProperty]
    private bool _isHeld;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDrive))]
    private bool _isForced;

    [ObservableProperty]
    private string _forceText = string.Empty;

    /// <summary>Text typed by the user to write a register value.</summary>
    [ObservableProperty]
    private string _input = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private double _sliderValue;

    /// <summary>Whether the user marked the digital input as an NC contact (1 when idle).</summary>
    [ObservableProperty]
    private bool _isNormallyClosed;

    /// <summary>Point address for a Modbus client in Factory I/O names (for example "Coil 3").</summary>
    [ObservableProperty]
    private string _modbusText = string.Empty;

    /// <param name="point">I/O point.</param>
    /// <param name="groupTitle">Module title.</param>
    /// <param name="description">Operand description from the project.</param>
    /// <param name="usage">Short summary of uses in LAD/HMI.</param>
    /// <param name="usageDetails">List of places of use.</param>
    /// <param name="setValue">Writes a register value set with the slider.</param>
    public IoRow(IoPoint point, string groupTitle, string description, string usage, string usageDetails, Action<IoRow, long> setValue)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(setValue);

        Point = point;
        GroupTitle = groupTitle;
        Description = description;
        Usage = usage;
        UsageDetails = usageDetails;
        SignalText = IoSignal.Describe(point);
        _setValue = setValue;
        Resolution = IoSignal.DefaultInputResolution(point);
    }

    public IoPoint Point { get; }

    public OperandAddress Address => Point.Address;

    public string AddressText => Point.Address.ToString();

    public string GroupTitle { get; }

    public string Description { get; }

    public string Usage { get; }

    public string UsageDetails { get; }

    public string SignalText { get; }

    public bool IsBit => Point.Address.Type.IsBit();

    public bool IsDigitalInput => Point.Kind == IoPointKind.DigitalInput;

    public bool IsDigitalOutput => Point.Kind == IoPointKind.DigitalOutput;

    /// <summary>Input register whose value can be held in every scan.</summary>
    public bool IsHoldableRegister => Point.Kind is IoPointKind.AnalogInput or IoPointKind.Temperature or IoPointKind.LoadCell;

    public bool IsCounter => Point.Kind == IoPointKind.Counter;

    public bool IsWritableRegister => IsHoldableRegister || IsCounter;

    public bool HasResolution => Point.Kind == IoPointKind.AnalogInput && Scale is not null;

    public bool HasSlider => IsHoldableRegister && Scale is not null;

    public IReadOnlyList<int> Resolutions { get; } = IoSignal.InputResolutions;

    /// <summary>Signal scale for the selected resolution; null when the range is not known.</summary>
    public IoScale? Scale { get; private set; }

    public double SliderMinimum => Scale?.RawMinimum ?? 0;

    public double SliderMaximum => Scale?.RawMaximum ?? 0;

    /// <summary>The digital input buttons are active when the bit is not forced.</summary>
    public bool CanDrive => !IsForced;

    /// <summary>Shows the state read from the controller in the row.</summary>
    public void Apply(long raw, bool isHeld, bool? forced)
    {
        _raw = raw;
        _hasValue = true;
        IsOn = IsBit && raw != 0;
        ValueText = IsBit ? (raw != 0 ? "1" : "0") : raw.ToString(CultureInfo.InvariantCulture);
        EngineeringText = FormatEngineering();
        IsHeld = isHeld;
        IsForced = forced.HasValue;
        ForceText = forced switch
        {
            true => TextFormat.Format(AppText.Io_ForcedState, 1),
            false => TextFormat.Format(AppText.Io_ForcedState, 0),
            null => string.Empty,
        };

        _isApplying = true;
        SliderValue = ClampToSlider(raw);
        _isApplying = false;
    }

    partial void OnResolutionChanged(int value)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // A control removed from the tree can write an empty value; without a valid number of bits the scale is kept.
        if (value is < 1 or > 15)
        {
            return;
        }

        Scale = IoSignal.GetScale(Point, value);

        // [WARNINGS AND CONSEQUENCES]
        // A change of the slider range must not write a value by itself, so the notifications run under the guard.
        _isApplying = true;
        OnPropertyChanged(nameof(SliderMinimum));
        OnPropertyChanged(nameof(SliderMaximum));
        SliderValue = ClampToSlider(_raw);
        _isApplying = false;

        EngineeringText = FormatEngineering();
    }

    partial void OnSliderValueChanged(double value)
    {
        if (_isApplying)
        {
            return;
        }

        var raw = (long)Math.Round(value);
        if (raw != _raw)
        {
            _setValue(this, raw);
        }
    }

    private double ClampToSlider(long raw) => Math.Clamp(raw, SliderMinimum, SliderMaximum);

    private string FormatEngineering() =>
        _hasValue ? Scale?.Format(_raw, CultureInfo.CurrentCulture) ?? string.Empty : string.Empty;
}
