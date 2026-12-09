using LiveChartsCore.Drawing;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using Padding = LiveChartsCore.Drawing.Padding;

namespace BambuMonitor.Services;

/// <summary>
/// Fábrica de eixos que evita a sobreposição de rótulos: texto menor, rotação automática,
/// afastamento do eixo (padding), truncamento de nomes longos e rótulos alternados quando há muitos pontos.
/// </summary>
public static class ChartAxes
{
    public static Axis Category(IReadOnlyList<string> labels, SKColor textColor, int maxLabelChars = 12)
    {
        var shortLabels = labels.Select(l => Truncate(l, maxLabelChars)).ToList();

        // Muitos pontos (ex.: 30 dias): mostra um rótulo sim, outro não para não encavalar.
        int step = shortLabels.Count > 24 ? 3 : shortLabels.Count > 14 ? 2 : 1;
        if (step > 1)
        {
            for (int i = 0; i < shortLabels.Count; i++)
                if (i % step != 0) shortLabels[i] = string.Empty;
        }

        int longest = shortLabels.Count == 0 ? 0 : shortLabels.Max(l => l.Length);
        double rotation = shortLabels.Count > 7 || longest > 8 ? -35 : 0;

        return new Axis
        {
            Labels = shortLabels,
            LabelsPaint = new SolidColorPaint(textColor),
            TextSize = 11,
            LabelsRotation = rotation,
            MinStep = 1,
            ForceStepToMin = true,
            Padding = new Padding(0, 10, 0, 4),
            ShowSeparatorLines = false
        };
    }

    public static Axis Value(SKColor textColor, SKColor gridColor) => new()
    {
        LabelsPaint = new SolidColorPaint(textColor),
        SeparatorsPaint = new SolidColorPaint(gridColor),
        TextSize = 11,
        Padding = new Padding(0, 0, 8, 0)
    };

    private static string Truncate(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }
}
