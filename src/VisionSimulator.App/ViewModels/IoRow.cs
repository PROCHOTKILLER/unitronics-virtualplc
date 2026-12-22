using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.App.ViewModels;

/// <summary>Wiersz panelu wejść i wyjść: punkt I/O, bieżąca wartość i pola sterowania.</summary>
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

    /// <summary>Tekst wpisywany przez użytkownika do zapisu wartości rejestru.</summary>
    [ObservableProperty]
    private string _input = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private double _sliderValue;

    /// <summary>Czy użytkownik oznaczył wejście cyfrowe jako styk NC (w spoczynku 1).</summary>
    [ObservableProperty]
    private bool _isNormallyClosed;

    /// <summary>Adres punktu dla klienta Modbus w nazwach Factory I/O (np. „Coil 3”).</summary>
    [ObservableProperty]
    private string _modbusText = string.Empty;

    /// <param name="point">Punkt I/O.</param>
    /// <param name="groupTitle">Tytuł modułu.</param>
    /// <param name="description">Opis operandu z projektu.</param>
    /// <param name="usage">Skrót użyć w LAD/HMI.</param>
    /// <param name="usageDetails">Lista miejsc użycia.</param>
    /// <param name="setValue">Zapis wartości rejestru ustawionej suwakiem.</param>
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

    /// <summary>Rejestr wejścia, którego wartość można trzymać w każdym skanie.</summary>
    public bool IsHoldableRegister => Point.Kind is IoPointKind.AnalogInput or IoPointKind.Temperature or IoPointKind.LoadCell;

    public bool IsCounter => Point.Kind == IoPointKind.Counter;

    public bool IsWritableRegister => IsHoldableRegister || IsCounter;

    public bool HasResolution => Point.Kind == IoPointKind.AnalogInput && Scale is not null;

    public bool HasSlider => IsHoldableRegister && Scale is not null;

    public IReadOnlyList<int> Resolutions { get; } = IoSignal.InputResolutions;

    /// <summary>Skala sygnału dla wybranej rozdzielczości; null, gdy zakres nie jest znany.</summary>
    public IoScale? Scale { get; private set; }

    public double SliderMinimum => Scale?.RawMinimum ?? 0;

    public double SliderMaximum => Scale?.RawMaximum ?? 0;

    /// <summary>Przyciski wejścia cyfrowego są aktywne, gdy bit nie jest wymuszony.</summary>
    public bool CanDrive => !IsForced;

    /// <summary>Pokazuje w wierszu stan odczytany ze sterownika.</summary>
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
            true => "WYMUSZONE = 1",
            false => "WYMUSZONE = 0",
            null => string.Empty,
        };

        _isApplying = true;
        SliderValue = ClampToSlider(raw);
        _isApplying = false;
    }

    partial void OnResolutionChanged(int value)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Kontrolka po wyrzuceniu z drzewa potrafi zapisać pustą wartość; bez poprawnej liczby bitów skala zostaje.
        if (value is < 1 or > 15)
        {
            return;
        }

        Scale = IoSignal.GetScale(Point, value);

        // [OSTRZEŻENIA I KONSEKWENCJE]
        // Zmiana zakresu suwaka nie może sama zapisać wartości, więc powiadomienia idą pod strażnikiem.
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
