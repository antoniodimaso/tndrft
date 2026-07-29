using System.Text.RegularExpressions;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Domain.Validation;

public static partial class DomainRules
{
    public const int MaxTitleLength = 240;
    public const long MaxAssetBytes = 100L * 1024L * 1024L;

    public static IReadOnlyList<string> Validate(MerdProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var errors = new List<string>();
        var ids = new HashSet<Guid>();

        if (string.IsNullOrWhiteSpace(project.Document.Title))
        {
            errors.Add("Il documento deve avere un titolo.");
        }

        if (project.Document.FormatVersion is < 1 or > MerdDocument.CurrentFormatVersion)
        {
            errors.Add($"Versione formato non supportata: {project.Document.FormatVersion}.");
        }

        foreach (var node in project.Document.Traverse())
        {
            if (!ids.Add(node.Id))
            {
                errors.Add($"Identificatore duplicato nel nodo '{node.Title}'.");
            }

            if (string.IsNullOrWhiteSpace(node.Title) || node.Title.Length > MaxTitleLength)
            {
                errors.Add("Ogni nodo deve avere un titolo valido.");
            }

            if (node.IsPage)
            {
                if (node.Page is null)
                {
                    errors.Add($"La pagina '{node.Title}' non contiene dati pagina.");
                }

                if (node.Children.Count != 0)
                {
                    errors.Add($"La pagina '{node.Title}' non può contenere nodi figli.");
                }
            }
            else if (node.Page is not null)
            {
                errors.Add($"Il contenitore '{node.Title}' non può contenere dati pagina.");
            }

            if (node.Page is not null)
            {
                ValidatePage(node.Page, project, errors, ids);
            }
        }

        if (project.Document.FindFirstPage() is null)
        {
            errors.Add("Il documento deve contenere almeno una pagina.");
        }

        foreach (var asset in project.Assets.Values)
        {
            if (asset.Data.LongLength > MaxAssetBytes)
            {
                errors.Add($"L'asset '{asset.FileName}' supera il limite di {MaxAssetBytes} byte.");
            }
        }

        return errors;
    }

    private static void ValidatePage(PageContent page, MerdProject project, ICollection<string> errors, ISet<Guid> ids)
    {
        if (!ids.Add(page.Id))
        {
            errors.Add("Identificatore pagina duplicato.");
        }

        if (page.Settings.WidthMm <= 0 || page.Settings.HeightMm <= 0)
        {
            errors.Add("Le dimensioni della pagina devono essere positive.");
        }

        foreach (var block in page.Blocks)
        {
            if (!ids.Add(block.Id))
            {
                errors.Add("Identificatore blocco duplicato.");
            }

            switch (block)
            {
                case ImageBlock image when !project.Assets.ContainsKey(image.AssetId):
                    errors.Add($"Immagine con asset mancante: {image.AssetId}.");
                    break;
                case MathBlock math when string.IsNullOrWhiteSpace(math.Latex):
                    errors.Add("Una formula matematica non può essere vuota.");
                    break;
                case DrawingBlock drawing:
                    foreach (var point in drawing.Strokes.SelectMany(stroke => stroke.Points))
                    {
                        if (point.X is < 0 or > 1 || point.Y is < 0 or > 1)
                        {
                            errors.Add("Un punto di disegno è fuori dall'intervallo normalizzato 0..1.");
                            break;
                        }
                    }
                    break;
                case ParagraphBlock paragraph:
                    foreach (var run in paragraph.Runs)
                    {
                        if (!IsColor(run.Style.ForegroundHex) || (run.Style.HighlightHex is not null && !IsColor(run.Style.HighlightHex)))
                        {
                            errors.Add("Colore testo non valido.");
                        }
                    }
                    break;
            }
        }
    }

    private static bool IsColor(string value) => ColorRegex().IsMatch(value);

    [GeneratedRegex("^#[0-9A-Fa-f]{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorRegex();
}
