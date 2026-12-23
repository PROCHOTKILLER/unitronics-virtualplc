using System.Globalization;
using System.Text;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Expression of a formula block: decoder of the binary parameters, text parser and evaluation without any dependency
/// on the controller memory (the caller passes the parameter values).
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Parsing happens once, when the program is compiled, into reverse Polish notation. Evaluation in the scan
/// allocates no memory and throws no exceptions: data errors are returned as anomaly text.
/// </remarks>
internal sealed class FormulaExpression
{
    private const int MaxTextLength = 512;
    private const int MaxNesting = 64;
    private const byte BlobMarker = 0x64;
    private const int HeaderLength = 4;
    private const int TagLength = 2;
    private const int OperandEntryLength = 4;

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

    /// <summary>Parameter names in the order of their first occurrence in the text.</summary>
    public IReadOnlyList<string> ParameterNames { get; }

    /// <summary>The text has a non-integer number or a function with a real result, so the calculation is done in double.</summary>
    public bool RequiresReal { get; }

    private static string DivisionByZero => CoreText.Formula_DivisionByZero;

    private static string NotFinite => CoreText.Formula_NotFinite;

    // [ALGORITHM AND MATH]
    // Parameter layout: byte 0 = 0x64, byte 2 = text length L, byte 3 = number of operands n; at the end the ASCII text
    // (L bytes), the "OP" marker and n pairs (type u16, address u16). The position of "OP" is length − 4n − 2.
    /// <summary>Reads a formula from the binary element parameters; the number of names in the text must equal the number of operands.</summary>
    public static bool TryRead(ReadOnlySpan<byte> blob, out FormulaExpression? formula, out string error)
    {
        formula = null;
        if (blob.Length < HeaderLength + TagLength || blob[0] != BlobMarker)
        {
            error = CoreText.Formula_NoParameters;
            return false;
        }

        int textLength = blob[2];
        int operandCount = blob[3];
        var tag = blob.Length - (OperandEntryLength * operandCount) - TagLength;
        var textStart = tag - textLength;
        if (textStart < HeaderLength || blob[tag] != (byte)'O' || blob[tag + 1] != (byte)'P')
        {
            error = CoreText.Formula_InconsistentLengths;
            return false;
        }

        if (!TryParse(Encoding.ASCII.GetString(blob.Slice(textStart, textLength)), out var parsed, out error))
        {
            return false;
        }

        if (parsed!.ParameterNames.Count != operandCount)
        {
            error = CoreText.Formula_NameCount;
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
            error = CoreText.Formula_TooLong;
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

    /// <summary>Integer evaluation (integer division, overflow wraps around); false = data error.</summary>
    public bool TryEvaluate(ReadOnlySpan<long> parameters, out long result, out string error)
    {
        result = 0;
        error = string.Empty;
        if (RequiresReal || parameters.Length < ParameterNames.Count)
        {
            error = CoreText.Formula_NotInteger;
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

    /// <summary>Floating-point evaluation; division by zero, NaN and infinity are data errors.</summary>
    public bool TryEvaluate(ReadOnlySpan<double> parameters, out double result, out string error)
    {
        result = 0;
        error = string.Empty;
        if (parameters.Length < ParameterNames.Count)
        {
            error = CoreText.Formula_TooFewOperands;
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

    // [ERROR HANDLING AND EDGE CASES]
    // long.MinValue / -1 throws OverflowException also in an unchecked context, so division by -1 is a negation.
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

    // [ALGORITHM AND MATH]
    // Exponentiation by squaring (at most 63 steps). A negative exponent gives 1/a^n truncated to an integer,
    // that is 0 except for the base ±1; the base 0 is then a division by zero.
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

    // [ALGORITHM AND MATH]
    // Recursive descent: sum → product → unary minus → power (right associative) → factor.
    // The nesting limit protects the thread stack against a damaged file.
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
            return _position == text.Length || Fail(CoreText.Formula_UnexpectedCharacter);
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
                return Fail(CoreText.Formula_TooDeep);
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
                return Fail(CoreText.Formula_UnexpectedEnd);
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
                return Fail(CoreText.Formula_UnexpectedCharacter);
            }

            return ParseSum() && (Accept(')') || Fail(CoreText.Formula_MissingParenthesis));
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
                return Fail(CoreText.Formula_InvalidNumber);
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
                return Fail(CoreText.Formula_UnknownFunction);
            }

            if (!ParseSum())
            {
                return false;
            }

            if (function == Operation.Power && !(Accept(',') && ParseSum()))
            {
                return Fail(CoreText.Formula_PowerArguments);
            }

            if (!Accept(')'))
            {
                return Fail(CoreText.Formula_InvalidArguments);
            }

            RequiresReal |= function is not (Operation.Abs or Operation.Power);
            Program.Add(new Instruction(function));
            return true;
        }

        // Function names only: the arithmetic operations of the enumeration are not available by name.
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

        // Keeps the first error: later ones usually result from it.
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
