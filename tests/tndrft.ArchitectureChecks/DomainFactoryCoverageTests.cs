using System.Text.Json.Nodes;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class DomainFactoryCoverageTests
{
    [Fact]
    public void PublicFactoriesRejectInvalidLocalInvariants()
    {
        Assert.Throws<ArgumentException>(() => TextStyle.Create(""));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Create(fontSizePt: 0));
        Assert.Throws<ArgumentException>(() => TextStyle.Create(foregroundHex: ""));
        Assert.Throws<ArgumentOutOfRangeException>(() => ParagraphStyle.Create((ParagraphAlignment)999));
        Assert.Throws<ArgumentOutOfRangeException>(() => ParagraphStyle.Create(spaceBeforePt: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ParagraphStyle.Create(lineSpacing: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageSettings.Create(widthMm: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageSettings.Create(heightMm: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageSettings.Create(marginTopMm: -1));
        Assert.Throws<ArgumentException>(() => PageSettings.Create(backgroundHex: ""));

        Assert.Throws<ArgumentException>(() => ParagraphBlock.Create(
            Guid.Empty, ParagraphRole.Normal, ParagraphStyle.Default, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => ParagraphBlock.Create(
            Guid.NewGuid(), (ParagraphRole)999, ParagraphStyle.Default, []));
        Assert.Throws<ArgumentException>(() => ListBlock.Create(
            Guid.Empty, false, 1, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => ListBlock.Create(false, 0, []));
        Assert.Throws<ArgumentException>(() => HorizontalRuleBlock.Create(Guid.Empty, 1, "#FF000000"));
        Assert.Throws<ArgumentOutOfRangeException>(() => HorizontalRuleBlock.Create(0));
        Assert.Throws<ArgumentException>(() => HorizontalRuleBlock.Create(colorHex: ""));

        Assert.Throws<ArgumentException>(() => PluginBlock.Create(
            Guid.Empty, "test.plugin", "block", 1, PluginPayload.EmptyObject));
        Assert.Throws<ArgumentException>(() => PluginBlock.Create("", "block", 1, PluginPayload.EmptyObject));
        Assert.Throws<ArgumentException>(() => PluginBlock.Create("test.plugin", "", 1, PluginPayload.EmptyObject));
        Assert.Throws<ArgumentOutOfRangeException>(() => PluginBlock.Create(
            "test.plugin", "block", 0, PluginPayload.EmptyObject));
        Assert.Throws<ArgumentException>(() => PluginRecoveryRepresentation.Create(""));
        Assert.Throws<ArgumentException>(() => ProjectAsset.Create(Guid.Empty, "file", "type", []));
        Assert.Throws<ArgumentException>(() => ProjectAsset.Create(Guid.NewGuid(), "", "type", []));
        Assert.Throws<ArgumentException>(() => ProjectAsset.Create(Guid.NewGuid(), "file", "", []));
    }

    [Fact]
    public void CopyFactoriesPreserveIdentityAndReplaceOnlyRequestedState()
    {
        var style = TextStyle.Create("Inter", 12, "#FF112233", "#FF445566",
            bold: true, italic: true, underline: true, strikethrough: true,
            code: true, superscript: true, subscript: true);
        Assert.False(style.WithBold(false).Bold);
        Assert.False(style.WithItalic(false).Italic);
        Assert.False(style.WithStrikethrough(false).Strikethrough);
        Assert.False(style.WithCode(false).Code);
        Assert.Equal(style.FontFamily, style.Clone().FontFamily);

        var block = PluginBlock.Create("test.plugin", "block", 1,
            PluginPayload.FromJsonObject(new JsonObject { ["value"] = 1 }),
            recoveryRepresentation: PluginRecoveryRepresentation.Create("Fallback", "text"));
        Assert.Equal(block.Id, block.WithPayload(PluginPayload.EmptyObject, 2).Id);
        Assert.Equal("other", block.WithIdentity(block.Id, "test.plugin", "other", 1).TypeId);
        Assert.Empty(block.WithContent(PluginPayload.EmptyObject, [], null, null).AssetIds);

        var inline = PluginInlineContent.Create("test.plugin", "inline", 1, PluginPayload.EmptyObject);
        Assert.Equal(2, inline.WithPayload(PluginPayload.EmptyObject, 2).SchemaVersion);
        Assert.Equal("other", inline.WithIdentity("test.plugin", "other", 1).TypeId);
        Assert.NotNull(inline.WithContent(PluginPayload.EmptyObject, [], PluginRecoveryRepresentation.Create("x"), null).RecoveryRepresentation);

        var run = InlineRun.FromText("text", style);
        Assert.Equal(run.Id, run.AsText("other").Id);
        Assert.True(run.WithPluginContent(inline).IsPluginContent);
        var list = ListBlock.Create(false, 1, [ListItemContent.Create(ParagraphStyle.Default, [run])]);
        Assert.Empty(list.WithItems([]).Items);
    }
}
