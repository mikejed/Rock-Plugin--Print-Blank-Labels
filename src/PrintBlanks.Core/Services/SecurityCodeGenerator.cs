using System.Text;

namespace PrintBlanks.Core;

public enum CodeMode { Random, Sequential }

/// <summary>
/// Generates per-set security codes (spec §8). Random mode mirrors Rock's core config:
/// a count of alphanumeric, alpha, and numeric characters (all random). Sequential mode
/// counts up from a start number, zero-padded to a length. Both prepend an optional prefix.
/// </summary>
public sealed class SecurityCodeGenerator
{
    private const string AlphaNumeric = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Alpha = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Numeric = "0123456789";

    private readonly Random _rng = new();
    private long _sequential;

    public CodeMode Mode { get; set; } = CodeMode.Random;
    public string Prefix { get; set; } = "";

    // Random mode: how many of each character class to emit (in this order).
    public int AlphaNumericCount { get; set; } = 2;
    public int AlphaCount { get; set; }
    public int NumericCount { get; set; }

    // Sequential mode: digits to pad to, and the next number to emit.
    public int Length { get; set; } = 4;
    public long SequentialStart { get => _sequential; set => _sequential = value; }

    public string Next()
    {
        if (Mode == CodeMode.Sequential)
        {
            var value = _sequential;        // emit the current number, then advance
            _sequential++;
            return Prefix + value.ToString().PadLeft(Math.Max(1, Length), '0');
        }

        var sb = new StringBuilder(Prefix);
        AppendRandom(sb, AlphaNumeric, AlphaNumericCount);
        AppendRandom(sb, Alpha, AlphaCount);
        AppendRandom(sb, Numeric, NumericCount);
        return sb.ToString();
    }

    private void AppendRandom(StringBuilder sb, string set, int count)
    {
        for (var i = 0; i < count; i++) sb.Append(set[_rng.Next(set.Length)]);
    }
}
