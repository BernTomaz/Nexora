using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Nexora.Infrastructure.Documents;

public static class PdfTextExtractor
{
    public static string Extract(byte[] bytes, CancellationToken token)
    {
        if (!bytes.AsSpan().StartsWith("%PDF-"u8))
        {
            throw new InvalidDataException("O arquivo não tem um cabeçalho PDF válido.");
        }

        string[] pages;
        try
        {
            using var pdf = PdfDocument.Open(bytes);
            if (pdf.NumberOfPages > 100)
            {
                throw new InvalidDataException("O PDF deve ter até 100 páginas.");
            }

            pages = new string[pdf.NumberOfPages];
            var totalLength = 0L;
            for (var i = 0; i < pages.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                pages[i] = ContentOrderTextExtractor.GetText(pdf.GetPage(i + 1)).Replace('\f', ' ');
                totalLength += pages[i].Length;
                if (totalLength > 1024 * 1024)
                {
                    throw new InvalidDataException("O texto extraído do PDF é grande demais.");
                }
            }
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException or InvalidDataException))
        {
            throw new InvalidDataException("Não foi possível ler o PDF. Verifique se o arquivo é válido e está sem senha.", exception);
        }

        if (pages.All(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException("O PDF não contém texto extraível. PDFs digitalizados precisam de OCR.");
        }

        // Preserve empty pages so that citations retain the original PDF page numbers.
        return string.Join('\f', pages);
    }
}
