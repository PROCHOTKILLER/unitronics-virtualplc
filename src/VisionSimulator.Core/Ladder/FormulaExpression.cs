using System.Globalization;
using System.Text;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Wyrażenie bloku formuły: dekoder parametrów binarnych, parser tekstu i obliczenie bez zależności od pamięci
/// sterownika (wartości parametrów przekazuje wywołujący).
/// </summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Parsowanie odbywa się raz, przy kompilacji programu, do zapisu w odwrotnej notacji polskiej. Obliczenie w skanie
/// nie alokuje pamięci i nie rzuca wyjątków: błędy danych wracają jako tekst anomalii.
/// </remarks>
internal sealed class FormulaExpression
{
    private const int MaxTextLength = 512;
    private const int MaxNesting = 64;
    private const byte BlobMarker = 0x64;
    private const int HeaderLength = 4;
    private const int TagLength = 2;
    private const int OperandEntryLength = 4;

    private const string DivisionByZero = "dzielenie przez zero w formule";
    private const string NotFinite = "wynik formuły nie jest skończoną liczbą";

    private readonly Instruction[] _program;

    private FormulaExpression(string text, Instruction[] program, string[] parameterNames, bool requiresReal)
    {
        Text = text;
        _program = program;
        ParameterNames = parameterNames;
        RequiresReal = requiresReal;
    }

    private enum Operation
    {
        Number,
        Parameter,
        Add,
        Subtract,
        Multiply,
        Divide,
        Power,
        Negate,
        Sqrt,
        Abs,
        Exp,
        Ln,
        Log10,
        Sin,
        Cos,
        Tan,
        ASin,
        ACos,
        ATan,
    }

    public string Text { get; }

    /// <summary>Nazwy parametrów w kolejności pierwszego wystąpienia w tekście.</summary>
    public IReadOnlyList<string> ParameterNames { get; }

    /// <summary>Tekst ma liczbę niecałkowitą albo funkcję o wyniku rzeczywistym — liczymy w double.</summary>
    public bool RequiresReal { get; }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Układ parametrów: bajt 0 = 0x64, bajt 2 = długość tekstu L, bajt 3 = liczba operandów n; na końcu tekst ASCII
    // (L bajtów), znacznik "OP" i n par (typ u16, adres u16). Pozycja "OP" to długość − 4n − 2.
    /// <summary>Czyta formułę z parametrów binarnych elementu; liczba nazw w tekście musi być równa liczbie operandów.</summary>
    public static bool TryRead(ReadOnlySpan<byte> blob, out FormulaExpression? formula, out string error)
    {
        formula = null;
        if (blob.Length < HeaderLength + TagLength || blob[0] != BlobMarker)
        {
            error = "brak parametrów formuły lub nieznany ich format";
            return false;
        }

        int textLength = blob[2];
        int operandCount = blob[3];
        var tag = blob.Length - (OperandEntryLength * operandCount) - TagLength;
        var textStart = tag - textLength;
        if (textStart < HeaderLength || blob[tag] != (byte)'O' || blob[tag + 1] != (byte)'P')
        {
            error = "niespójne długości w parametrach formuły";
            return false;
        }

        if (!TryParse(Encoding.ASCII.GetString(blob.Slice(textStart, textLength)), out var parsed, out error))
        {
            return false;
        }

        if (parsed!.ParameterNames.Count != operandCount)
        {
            error = "liczba nazw w formule różni się od liczby operandów";
            return false;
        }

        formula = parsed;
        return true;
    }

    public static bool TryParse(string text, out FormulaExpression? formula, out string error)
    {
        ArgumentNullException.ThrowIfNull(text);
        formula = null;
        if (text.Length > MaxTextLength)
        {
            error = "tekst formuły jest za długi";
            return false;
        }

        var parser = new Parser(text);
        if (!parser.Parse())
        {
            error = parser.Error;
            return false;
        }

        error = string.Empty;
        formula = new FormulaExpression(text, [.. parser.Program], [.. parser.Names], parser.RequiresReal);
        return true;
    }

    /// <summary>Obliczenie całkowite (dzielenie całkowite, przepełnienie zawija); false = błąd danych.</summary>
    public bool TryEvaluate(ReadOnlySpan<long> parameters, out long result, out string error)
    {
        result = 0;
        error = string.Empty;
        if (RequiresReal || parameters.Length < ParameterNames.Count)
        {
            error = "formuły nie można policzyć na liczbach całkowitych";
            return false;
        }

        Span<long> stack = stackalloc long[MaxTextLength];
        var top = 0;
        foreach (var instruction in _program)
        {
            switch (instruction.Operation)
            {
                case Operation.Number:
                    stack[top++] = instruction.Integer;
                    break;
                case Operation.Parameter:
                    stack[top++] = parameters[(int)instruction.Integer];
                    break;
                case Operation.Negate:
                    stack[top - 1] = unchecked(-stack[top - 1]);
                    break;
                case Operation.Abs:
                    stack[top - 1] = stack[top - 1] < 0 ? unchecked(-stack[top - 1]) : stack[top - 1];
                    break;
                default:
                    var right = stack[--top];
                    var left = stack[top - 1];
                    if (!TryApply(instruction.Operation, left, right, out stack[top - 1]))
                    {
                        error = DivisionByZero;
                        return false;
                    }

                    break;
            }
        }

        result = stack[0];
        return true;
    }

    /// <summary>Obliczenie zmiennoprzecinkowe; dzielenie przez zero, NaN i nieskończoność to błąd danych.</summary>
    public bool TryEvaluate(ReadOnlySpan<double> parameters, out double result, out string error)
    {
        result = 0;
        error = string.Empty;
        if (parameters.Length < ParameterNames.Count)
        {
            error = "za mało operandów formuły";
            return false;
        }

        Span<double> stack = stackalloc double[MaxTextLength];
        var top = 0;
        foreach (var instruction in _program)
        {
            switch (instruction.Operation)
            {
                case Operation.Number:
                    stack[top++] = instruction.Real;
                    break;
                case Operation.Parameter:
                    stack[top++] = parameters[(int)instruction.Integer];
                    break;
                case Operation.Add:
                    top--;
                    stack[top - 1] += stack[top];
                    break;
                case Operation.Subtract:
                    top--;
                    stack[top - 1] -= stack[top];
                    break;
                case Operation.Multiply:
                    top--;
                    stack[top - 1] *= stack[top];
                    break;
                case Operation.Divide:
                    top--;
                    if (stack[top] == 0)
                    {
                        error = DivisionByZero;
                        return false;
                    }

                    stack[top - 1] /= stack[top];
                    break;
                case Operation.Power:
                    top--;
                    stack[top - 1] = Math.Pow(stack[top - 1], stack[top]);
                    break;
                default:
                    stack[top - 1] = ApplyFunction(instruction.Operation, stack[top - 1]);
                    break;
            }
        }

        result = stack[0];
        if (!double.IsFinite(result))
        {
            error = NotFinite;
            return false;
        }

        return true;
    }

    private static double ApplyFunction(Operation operation, double value) => operation switch
    {
        Operation.Negate => -value,
        Operation.Sqrt => Math.Sqrt(value),
        Operation.Abs => Math.Abs(value),
        Operation.Exp => Math.Exp(value),
        Operation.Ln => Math.Log(value),
        Operation.Log10 => Math.Log10(value),
        Operation.Sin => Math.Sin(value),
        Operation.Cos => Math.Cos(value),
        Operation.Tan => Math.Tan(value),
        Operation.ASin => Math.Asin(value),
        Operation.ACos => Math.Acos(value),
        Operation.ATan => Math.Atan(value),
        _ => double.NaN,
    };

    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
    // long.MinValue / -1 rzuca OverflowException także w kontekście unchecked, więc dzielenie przez -1 to negacja.
    private static bool TryApply(Operation operation, long left, long right, out long result)
    {
        switch (operation)
        {
            case Operation.Add:
                result = unchecked(left + right);
                return true;
            case Operation.Subtract:
                result = unchecked(left - right);
                return true;
            case Operation.Multiply:
                result = unchecked(left * right);
                return true;
            case Operation.Divide:
                result = right switch
                {
                    0 => 0,
                    -1 => unchecked(-left),
                    _ => left / right,
                };
                return right != 0;
            case Operation.Power:
                return TryPower(left, right, out result);
            default:
                result = 0;
                return false;
        }
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Potęgowanie przez podnoszenie do kwadratu (najwyżej 63 kroki). Ujemny wykładnik daje 1/a^n obcięte do
    // liczby całkowitej, czyli 0 poza podstawą ±1; podstawa 0 to wtedy dzielenie przez zero.
    private static bool TryPower(long value, long exponent, out long result)
    {
        if (exponent < 0)
        {
            result = value switch
            {
                1 => 1,
                -1 => (exponent & 1) == 0 ? 1 : -1,
                _ => 0,
            };
            return value != 0;
        }

        result = 1;
        var factor = value;
        for (var remaining = exponent; remaining > 0; remaining >>= 1)
        {
            if ((remaining & 1) != 0)
            {
                result = unchecked(result * factor);
            }

            factor = unchecked(factor * factor);
        }

        return true;
    }

    private readonly record struct Instruction(Operation Operation, long Integer = 0, double Real = 0);

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Zejście rekurencyjne: suma → iloczyn → minus jednoargumentowy → potęga (prawostronnie łączna) → czynnik.
    // Limit zagnieżdżenia chroni stos wątku przed uszkodzonym plikiem.
    private sealed class Parser(string text)
    {
        private int _position;
        private int _depth;

        public List<Instruction> Program { get; } = [];

        public List<string> Names { get; } = [];

        public bool RequiresReal { get; private set; }

        public string Error { get; private set; } = string.Empty;

        public bool Parse()
        {
            if (!ParseSum())
            {
                return false;
            }

            SkipSpaces();
            return _position == text.Length || Fail("nieoczekiwany znak w formule");
        }

        private bool ParseSum()
        {
            if (!ParseProduct())
            {
                return false;
            }

            while (true)
            {
                Operation operation;
                if (Accept('+'))
                {
                    operation = Operation.Add;
                }
                else if (Accept('-'))
                {
                    operation = Operation.Subtract;
                }
                else
                {
                    return true;
                }

                if (!ParseProduct())
                {
                    return false;
                }

                Program.Add(new Instruction(operation));
            }
        }

        private bool ParseProduct()
        {
            if (!ParseUnary())
            {
                return false;
            }

            while (true)
            {
                Operation operation;
                if (Accept('*'))
                {
                    operation = Operation.Multiply;
                }
                else if (Accept('/'))
                {
                    operation = Operation.Divide;
                }
                else
                {
                    return true;
                }

                if (!ParseUnary())
                {
                    return false;
                }

                Program.Add(new Instruction(operation));
            }
        }

        private bool ParseUnary()
        {
            if (++_depth > MaxNesting)
            {
                return Fail("zbyt głęboko zagnieżdżona formuła");
            }

            bool parsed;
            if (Accept('-'))
            {
                parsed = ParseUnary();
                if (parsed)
                {
                    Program.Add(new Instruction(Operation.Negate));
                }
            }
            else
            {
                parsed = ParsePower();
            }

            _depth--;
            return parsed;
        }

        private bool ParsePower()
        {
            if (!ParsePrimary())
            {
                return false;
            }

            if (!Accept('^'))
            {
                return true;
            }

            if (!ParseUnary())
            {
                return false;
            }

            Program.Add(new Instruction(Operation.Power));
            return true;
        }

        private bool ParsePrimary()
        {
            SkipSpaces();
            if (_position >= text.Length)
            {
                return Fail("formuła kończy się przedwcześnie");
            }

            var first = text[_position];
            if (char.IsAsciiDigit(first) || first == '.')
            {
                return ParseNumber();
            }

            if (char.IsAsciiLetter(first) || first == '_')
            {
                return ParseName();
            }

            if (!Accept('('))
            {
                return Fail("nieoczekiwany znak w formule");
            }

            return ParseSum() && (Accept(')') || Fail("brak nawiasu zamykającego w formule"));
        }

        private bool ParseNumber()
        {
            var start = _position;
            while (_position < text.Length && (char.IsAsciiDigit(text[_position]) || text[_position] == '.'))
            {
                _position++;
            }

            var token = text.AsSpan(start, _position - start);
            if (!double.TryParse(token, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var real) || !double.IsFinite(real))
            {
                return Fail("błędna liczba w formule");
            }

            if (!long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var integer))
            {
                if (real != Math.Floor(real))
                {
                    RequiresReal = true;
                }

                integer = real < long.MaxValue ? (long)real : long.MaxValue;
            }

            Program.Add(new Instruction(Operation.Number, integer, real));
            return true;
        }

        private bool ParseName()
        {
            var start = _position;
            while (_position < text.Length && (char.IsAsciiLetterOrDigit(text[_position]) || text[_position] == '_'))
            {
                _position++;
            }

            var name = text[start.._position];
            if (!Accept('('))
            {
                var index = Names.IndexOf(name);
                if (index < 0)
                {
                    index = Names.Count;
                    Names.Add(name);
                }

                Program.Add(new Instruction(Operation.Parameter, index));
                return true;
            }

            if (!TryGetFunction(name, out var function))
            {
                return Fail("nieznana funkcja w formule");
            }

            if (!ParseSum())
            {
                return false;
            }

            if (function == Operation.Power && !(Accept(',') && ParseSum()))
            {
                return Fail("funkcja Power wymaga dwóch argumentów");
            }

            if (!Accept(')'))
            {
                return Fail("błędna lista argumentów funkcji w formule");
            }

            RequiresReal |= function is not (Operation.Abs or Operation.Power);
            Program.Add(new Instruction(function));
            return true;
        }

        // Tylko nazwy funkcji: działania arytmetyczne z wyliczenia nie są dostępne pod nazwą.
        private static bool TryGetFunction(string name, out Operation function)
        {
            for (var candidate = Operation.Sqrt; candidate <= Operation.ATan; candidate++)
            {
                if (string.Equals(name, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    function = candidate;
                    return true;
                }
            }

            function = Operation.Power;
            return string.Equals(name, nameof(Operation.Power), StringComparison.OrdinalIgnoreCase);
        }

        private bool Accept(char symbol)
        {
            SkipSpaces();
            if (_position >= text.Length || text[_position] != symbol)
            {
                return false;
            }

            _position++;
            return true;
        }

        private void SkipSpaces()
        {
            while (_position < text.Length && char.IsWhiteSpace(text[_position]))
            {
                _position++;
            }
        }

        // Zachowuje pierwszy błąd: dalsze wynikają zwykle z niego.
        private bool Fail(string message)
        {
            if (Error.Length == 0)
            {
                Error = message;
            }

            return false;
        }
    }
}
