using Nexora.Infrastructure.Documents;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed class PdfTextExtractorTests
{
    [Theory]
    [InlineData("not a PDF")]
    [InlineData("%PDF-1.7\ncorrupt document")]
    public void RejectsInvalidPdf(string content)
    {
        Assert.Throws<InvalidDataException>(() => PdfTextExtractor.Extract(
            System.Text.Encoding.UTF8.GetBytes(content), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void RejectsMoreThanOneHundredPages()
    {
        var builder = new PdfDocumentBuilder();
        for (var i = 0; i < 101; i++)
            builder.AddPage(PageSize.A4);
        var error = Assert.Throws<InvalidDataException>(() =>
            PdfTextExtractor.Extract(builder.Build(), TestContext.Current.CancellationToken));
        Assert.Contains("100", error.Message);
    }

    [Fact]
    public void PreservesEmptyPagesAndHonorsCancellation()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(PageSize.A4);
        builder.AddPage(PageSize.A4).AddText("Evidence", 12, new PdfPoint(25, 700), font);
        builder.AddPage(PageSize.A4);
        var bytes = builder.Build();
        var pages = PdfTextExtractor.Extract(bytes, TestContext.Current.CancellationToken).Split('\f');
        Assert.Equal(3, pages.Length);
        Assert.True(string.IsNullOrWhiteSpace(pages[0]));
        Assert.Contains("Evidence", pages[1]);
        Assert.True(string.IsNullOrWhiteSpace(pages[2]));
        Assert.ThrowsAny<OperationCanceledException>(() => PdfTextExtractor.Extract(bytes, new CancellationToken(true)));
    }
    [Fact]
    public void RejectsPdfWithExcessiveExtractedText()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var line = new string('a', 220);
        for (var page = 0; page < 100; page++)
        {
            var pdfPage = builder.AddPage(PageSize.A4);
            for (var row = 0; row < 49; row++)
                pdfPage.AddText(line, 3, new PdfPoint(25, 800 - row * 12), font);
        }
        var error = Assert.Throws<InvalidDataException>(() =>
            PdfTextExtractor.Extract(builder.Build(), TestContext.Current.CancellationToken));
        Assert.Contains("grande demais", error.Message);
    }
}
