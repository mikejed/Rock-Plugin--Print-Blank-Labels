using System.Text;

namespace PrintBlanks.Core;

/// <summary>One label queued for printing, with its operator field configuration.</summary>
public sealed class QueuedLabel
{
    public required DesignedLabel Label { get; init; }
    public required IReadOnlyList<FieldState> Fields { get; init; }
    public string Name { get; init; } = "";
}

public sealed class BatchResult
{
    public string Zpl { get; init; } = "";
    public IReadOnlyList<string> SkippedFieldTypes { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Builds the full ZPL for a batch job (spec §9): for each of N sets, generate one code,
/// then render every queued label with that code substituted into its configured fields.
/// </summary>
public static class BatchBuilder
{
    public static BatchResult Build(IReadOnlyList<QueuedLabel> labels, int sets, SecurityCodeGenerator codes, int dpi = 203)
    {
        var sb = new StringBuilder();
        var skipped = new HashSet<string>();

        for (var s = 0; s < sets; s++)
        {
            var code = codes.Next();
            foreach (var q in labels)
            {
                var renderer = new ZplRenderer(dpi);
                sb.Append(renderer.Render(q.Label, new FieldValueProvider(q.Fields, code)));
                foreach (var sk in renderer.SkippedFieldTypes) skipped.Add(sk);
            }
        }

        return new BatchResult
        {
            Zpl = sb.ToString(),
            SkippedFieldTypes = skipped.ToList()
        };
    }
}
