using MERD.Application.Abstractions;
using WpfMath;
using WpfMath.Parsers;

namespace MERD.Wpf.Services;

public sealed class WpfMathRenderer : IMathRenderer
{
    public byte[] RenderPng(string latex, double fontSizePt = 18d)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        var formula = WpfTeXFormulaParser.Instance.Parse(latex);
        var scale = Math.Clamp(fontSizePt, 6d, 96d) * 96d / 72d;
        return formula.RenderToPng(scale, 4d, 4d, "Arial");
    }
}
