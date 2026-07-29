using System.Globalization;
using System.Security;
using System.Text;
using MERD.Domain.Blocks;

namespace MERD.ImportExport.Pdf;

internal static class SvgDrawingRenderer
{
    public static string Render(DrawingBlock drawing)
    {
        const int viewWidth = 1000;
        const int viewHeight = 600;
        var builder = new StringBuilder();
        builder.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ")
            .Append(viewWidth).Append(' ').Append(viewHeight).Append("\">");
        builder.Append("<rect width=\"100%\" height=\"100%\" fill=\"")
            .Append(ToCssColor(drawing.BackgroundHex)).Append("\"/>");

        foreach (var stroke in drawing.Strokes.Where(stroke => stroke.Points.Count > 1))
        {
            builder.Append("<polyline fill=\"none\" stroke=\"")
                .Append(ToCssColor(stroke.ColorHex))
                .Append("\" stroke-linecap=\"round\" stroke-linejoin=\"round\" stroke-width=\"")
                .Append((stroke.ThicknessMm * 4d).ToString("0.###", CultureInfo.InvariantCulture))
                .Append("\" points=\"");

            foreach (var point in stroke.Points)
            {
                builder.Append((point.X * viewWidth).ToString("0.###", CultureInfo.InvariantCulture))
                    .Append(',')
                    .Append((point.Y * viewHeight).ToString("0.###", CultureInfo.InvariantCulture))
                    .Append(' ');
            }
            builder.Append("\"/>");
        }

        builder.Append("</svg>");
        return builder.ToString();
    }

    private static string ToCssColor(string color)
    {
        var value = color.Trim();
        if (value.Length == 9 && value[0] == '#')
        {
            return "#" + SecurityElement.Escape(value[3..]);
        }

        return "#000000";
    }
}
