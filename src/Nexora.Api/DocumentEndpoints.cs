using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Domain.Libraries;
using Nexora.Infrastructure.Ai;
using Nexora.Infrastructure.Documents;
using Nexora.Infrastructure.Persistence;

namespace Nexora.Api;

internal static class DocumentEndpoints
{
    private const int MaxFileBytes = 1024 * 1024;
    private const int MaxRequestBytes = MaxFileBytes + 16 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static void Map(RouteGroupBuilder libraries)
    {
        var documents = libraries.MapGroup("/{libraryId:guid}/documents");
        documents.MapGet("/", ListAsync);
        documents.MapGet("/{documentId:guid}", FindAsync);
        documents.MapDelete("/{documentId:guid}", DeleteAsync).AddEndpointFilter(AccountEndpoints.ValidateAntiforgery);
        documents.MapPost("/", UploadAsync)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .AddEndpointFilter(AccountEndpoints.ValidateAntiforgery);
    }

    private static async Task<IResult> ListAsync(
        Guid libraryId, ClaimsPrincipal user, NexoraDbContext db, OllamaEmbeddings embeddings, CancellationToken token)
    {
        if (!await OwnsLibraryAsync(libraryId, user, db, token))
        {
            return Results.NotFound();
        }

        var documents = await db.Documents.AsNoTracking().Where(document => document.LibraryId == libraryId)
            .OrderByDescending(document => document.CreatedAt).ThenBy(document => document.Id)
            .Select(document => new DocumentResponse(document.Id, document.FileName, document.SizeInBytes, document.CreatedAt,
                db.DocumentIndexes.Any(index => index.DocumentId == document.Id && index.Model == embeddings.Model)))
            .ToListAsync(token);
        return Results.Ok(documents);
    }

    private static async Task<IResult> UploadAsync(
        Guid libraryId, HttpRequest request, ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        if (!await OwnsLibraryAsync(libraryId, user, db, token))
        {
            return Results.NotFound();
        }

        if (request.ContentLength > MaxRequestBytes)
        {
            return Results.Problem(statusCode: 413, title: "O arquivo deve ter até 1 MiB.");
        }

        if (!request.HasFormContentType)
        {
            return InvalidFile("Envie um arquivo TXT ou PDF.");
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(token);
        }
        catch (Exception exception) when (exception is InvalidDataException ||
            exception is IOException and not BadHttpRequestException && !token.IsCancellationRequested)
        {
            return InvalidFile("O envio do arquivo é inválido.");
        }

        if (form.Files.Count != 1 || form.Files.GetFile("file") is not { } file || file.Length == 0)
        {
            return InvalidFile("Envie um único arquivo TXT ou PDF não vazio.");
        }

        if (file.Length > MaxFileBytes)
        {
            return Results.Problem(statusCode: 413, title: "O arquivo deve ter até 1 MiB.");
        }

        var fileName = Path.GetFileName(file.FileName.Replace('\\', '/'));
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (fileName.Length > 255 || fileName.Any(char.IsControl) || extension is not (".txt" or ".pdf"))
        {
            return InvalidFile("Use um nome de até 255 caracteres com a extensão .txt ou .pdf.");
        }

        var bytes = new byte[(int)file.Length];
        await using (var stream = file.OpenReadStream())
        {
            await stream.ReadExactlyAsync(bytes, token);
        }

        string text;
        try
        {
            text = extension == ".pdf" ? PdfTextExtractor.Extract(bytes, token) : StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return InvalidFile("Salve o TXT com a codificação UTF-8.");
        }
        catch (InvalidDataException exception)
        {
            return InvalidFile(exception.Message);
        }

        if (extension == ".txt" && (string.IsNullOrWhiteSpace(text) || text.Any(character =>
            char.IsControl(character) && character is not ('\r' or '\n' or '\t'))))
        {
            return InvalidFile("O TXT deve conter texto legível.");
        }

        var document = new LibraryDocument
        {
            LibraryId = libraryId,
            FileName = fileName,
            SizeInBytes = bytes.Length,
            Text = text
        };
        db.Documents.Add(document);
        await db.SaveChangesAsync(token);
        return Results.Json(
            new DocumentResponse(document.Id, document.FileName, document.SizeInBytes, document.CreatedAt, false),
            statusCode: 201);
    }

    private static async Task<IResult> FindAsync(Guid libraryId, Guid documentId, ClaimsPrincipal user,
        NexoraDbContext db, CancellationToken token)
    {
        if (!await OwnsLibraryAsync(libraryId, user, db, token)) return Results.NotFound();
        var document = await db.Documents.AsNoTracking().Where(d => d.Id == documentId && d.LibraryId == libraryId)
            .Select(d => new { d.Id, d.FileName, d.Text, d.SizeInBytes, d.CreatedAt }).SingleOrDefaultAsync(token);
        return document is null ? Results.NotFound() : Results.Ok(document);
    }

    private static async Task<IResult> DeleteAsync(Guid libraryId, Guid documentId, ClaimsPrincipal user,
        NexoraDbContext db, CancellationToken token)
    {
        if (!await OwnsLibraryAsync(libraryId, user, db, token)) return Results.NotFound();
        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId && d.LibraryId == libraryId, token);
        if (document is null) return Results.NotFound();
        db.DocumentIndexes.RemoveRange(await db.DocumentIndexes.Where(i => i.DocumentId == documentId).ToListAsync(token));
        db.Documents.Remove(document);
        await db.SaveChangesAsync(token);
        return Results.NoContent();
    }

    internal static Task<bool> OwnsLibraryAsync(
        Guid libraryId, ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        var ownerId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return db.Libraries.AnyAsync(library => library.Id == libraryId && library.OwnerId == ownerId, token);
    }

    private static IResult InvalidFile(string title) => Results.Problem(statusCode: 400, title: title);

    private sealed record DocumentResponse(Guid Id, string FileName, int SizeInBytes, DateTimeOffset CreatedAt, bool Indexed)
    {
        public string Status => "processed";
    }
}
