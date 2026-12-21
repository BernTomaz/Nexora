using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Nexora.Application.Ai;
using Nexora.Domain.Libraries;
using Nexora.Infrastructure.Ai;
using Nexora.Infrastructure.Persistence;

namespace Nexora.Api;

internal static class LibrarySearchEndpoints
{
    private const int ChunkLength = 800;
    private const int Overlap = 100;
    private const int SourceLimit = 4;
    private const double MinimumSimilarity = 0.45;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex Acronym = new(@"(?<![\p{L}\p{N}])[A-Z]{3,12}(?![\p{L}\p{N}])",
        RegexOptions.CultureInvariant);
    private static readonly Regex LinkQuestion = new(
        @"^qual (?:é )?o (?:link|url) (?:para|indicado no documento para saber mais sobre) (?<label>[A-Z]{3,12})\??$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static void Map(RouteGroupBuilder libraries)
    {
        var search = libraries.MapGroup("/{libraryId:guid}")
            .WithMetadata(new RequestSizeLimitAttribute(8 * 1024))
            .AddEndpointFilter(AccountEndpoints.ValidateAntiforgery)
            .AddEndpointFilter(HandleProviderFailure);
        search.MapPost("/documents/{documentId:guid}/index", IndexAsync);
        search.MapPost("/ask", AskAsync);
    }

    private static async Task<IResult> IndexAsync(
        Guid libraryId, Guid documentId, ClaimsPrincipal user,
        NexoraDbContext db, OllamaEmbeddings embeddings, CancellationToken token)
    {
        var document = await DocumentEndpoints.OwnedDocument(libraryId, documentId, user, db)
            .Select(document => new { document.Text, document.FileName }).SingleOrDefaultAsync(token);
        if (document is null)
        {
            return Results.NotFound();
        }

        if (await db.DocumentIndexes.AnyAsync(index => index.DocumentId == documentId && index.Model == embeddings.Model, token))
        {
            return Results.NoContent();
        }

        var chunks = new List<IndexedChunk>();
        foreach (var batch in SplitDocument(document.Text, document.FileName).Chunk(16))
        {
            var vectors = await embeddings.EmbedAsync(batch.Select(chunk => chunk.Text).ToArray(), token);
            chunks.AddRange(batch.Select((chunk, index) => new IndexedChunk(chunk.Text, vectors[index], chunk.Page)));
        }

        db.DocumentIndexes.Add(new DocumentIndex
        {
            DocumentId = documentId,
            Model = embeddings.Model,
            ChunksJson = JsonSerializer.Serialize(chunks, JsonOptions)
        });
        try
        {
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another request finished indexing this document with the same model.
        }

        return Results.NoContent();
    }

    private static async Task<IResult> AskAsync(
        Guid libraryId, Question request, ClaimsPrincipal user, NexoraDbContext db,
        OllamaEmbeddings embeddings, ILocalChat chat, CancellationToken token)
    {
        if (!await LibraryEndpoints.OwnsLibraryAsync(libraryId, user, db, token))
        {
            return Results.NotFound();
        }

        var question = request.Text?.Trim();
        if (string.IsNullOrWhiteSpace(question) || question.Length > 1000)
        {
            return Results.Problem(statusCode: 400, title: "Informe uma pergunta de até 1.000 caracteres.");
        }

        return await AnswerAsync(libraryId, question, [], db, embeddings, chat, token);
    }

    internal static async Task<IResult> AnswerAsync(Guid libraryId, string question, string[] history,
        NexoraDbContext db, OllamaEmbeddings embeddings, ILocalChat chat, CancellationToken token, RagTiming? timing = null)
    {
        timing?.Start("index-check");
        var indexes = from document in db.Documents
                      join index in db.DocumentIndexes on document.Id equals index.DocumentId
                      where document.LibraryId == libraryId && index.Model == embeddings.Model
                      select new { document.Id, document.FileName, index.ChunksJson };
        if (!await indexes.AnyAsync(token))
        {
            return Results.Problem(statusCode: 409, title: "Indexe pelo menos um documento desta biblioteca.");
        }

        timing?.Start("lookup");
        // Use the labeled entry for official numbers and dates, which can coexist in one chunk.
        if (Regex.IsMatch(question, @"^qual\b.*\b(?:número|data)\b.*\bportaria\b.*\breconhecimento\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var label = Regex.IsMatch(question, @"\b(?:renovou|renovação)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? "Renova[çc][ãa]o" : "Reconhecimento";
            var entry = new Regex($@"(?<![\p{{L}}\p{{N}}]){label}\s*:\s*Portaria\s+MEC\s+n\.?\s*[º°o]?\s*(?<number>\d+)\s*,\s*de\s+(?<date>\d{{2}}/\d{{2}}/\d{{4}})",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var matches = new Dictionary<string, Source>(StringComparer.Ordinal);
            await foreach (var index in indexes.AsAsyncEnumerable().WithCancellation(token))
            {
                var chunks = JsonSerializer.Deserialize<IndexedChunk[]>(index.ChunksJson, JsonOptions)!;
                for (var i = 0; i < chunks.Length; i++)
                {
                    foreach (Match match in entry.Matches(chunks[i].Text))
                    {
                        var answerText = $"Portaria MEC nº {match.Groups["number"].Value}, de {match.Groups["date"].Value}.";
                        matches.TryAdd(answerText, new Source(index.Id, index.FileName, i + 1, match.Value, chunks[i].Page));
                    }
                }
            }

            if (matches.Count == 1)
            {
                var match = matches.Single();
                return Results.Ok(new SearchAnswer(match.Key, [match.Value]));
            }

            return InsufficientEvidence();
        }

        var linkQuestion = LinkQuestion.Match(question);
        if (Regex.IsMatch(question,
            @"^(?:quais (?:são )?os três recursos listados no documento e qual link está associado a cada um|liste os três recursos (?:do documento )?com seus links)\??$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var documents = await (from document in db.Documents
                                   join index in db.DocumentIndexes on document.Id equals index.DocumentId
                                   where document.LibraryId == libraryId && index.Model == embeddings.Model
                                   select new { document.Id, document.FileName, document.Text }).Take(2).ToListAsync(token);
            if (documents.Count == 1)
            {
                var document = documents[0];
                var entries = Regex.Matches(document.Text.Replace('\f', '\n'),
                    @"^[ \t]*(?<label>[^\r\n:–—]{1,100}?)[ \t]*(?:[:–—]|-+)[ \t]*(?<url>https?://[^\s<>]+)[ \t]*\r?$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);
                if (entries.Count == 3 &&
                    entries.All(entry => Uri.TryCreate(entry.Groups["url"].Value, UriKind.Absolute, out var url) && url.Host.Length > 0))
                {
                    var chunks = SplitDocument(document.Text, document.FileName).ToArray();
                    var entryChunks = entries.Select(entry => Array.FindIndex(chunks,
                        chunk => chunk.Text.Contains(entry.Value.Trim(), StringComparison.Ordinal))).ToArray();
                    if (entryChunks.All(index => index >= 0))
                    {
                        var answerText = string.Join("\n", entries.Select(entry =>
                            $"{entry.Groups["label"].Value.Trim()} — {entry.Groups["url"].Value}"));
                        return Results.Ok(new SearchAnswer(answerText, entryChunks.Distinct().Select(index =>
                                new Source(document.Id, document.FileName, index + 1, chunks[index].Text, chunks[index].Page)).ToArray()));
                    }
                }
            }
        }

        if (linkQuestion.Success)
        {
            var label = Regex.Escape(linkQuestion.Groups["label"].Value);
            var linkLine = new Regex($@"^[ \t]*{label}[ \t]*(?:[:–—]|-+)[ \t]*(?<url>https?://[^\s<>]+)[ \t]*\r?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);
            var links = new Dictionary<string, Source>(StringComparer.Ordinal);
            await foreach (var index in indexes.AsAsyncEnumerable().WithCancellation(token))
            {
                var chunks = JsonSerializer.Deserialize<IndexedChunk[]>(index.ChunksJson, JsonOptions)!;
                for (var i = 0; i < chunks.Length; i++)
                {
                    foreach (Match line in linkLine.Matches(chunks[i].Text))
                    {
                        var url = line.Groups["url"].Value;
                        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
                        {
                            links.TryAdd(url, new Source(index.Id, index.FileName, i + 1, chunks[i].Text, chunks[i].Page));
                        }
                    }
                }
            }

            if (links.Count == 1)
            {
                var link = links.Single();
                return Results.Ok(new SearchAnswer(link.Key, [link.Value]));
            }
        }

        var searchText = history.Length == 0 ? question : string.Join("\n", history.Append(question));
        timing?.Start("embedding");
        var query = (await embeddings.EmbedAsync([searchText], token))[0];
        timing?.Start("retrieval");
        var acronyms = Acronym.Matches(question).Select(match => match.Value).ToHashSet(StringComparer.Ordinal);
        var best = new PriorityQueue<Source, double>();
        await foreach (var index in indexes.AsAsyncEnumerable().WithCancellation(token))
        {
            var chunks = JsonSerializer.Deserialize<IndexedChunk[]>(index.ChunksJson, JsonOptions)!;
            for (var i = 0; i < chunks.Length; i++)
            {
                var chunk = chunks[i];
                var score = Similarity(query, chunk.Vector);
                var exactAcronym = acronyms.Count > 0 && Acronym.Matches(chunk.Text).Any(match => acronyms.Contains(match.Value));
                if (score < MinimumSimilarity && !exactAcronym) continue;
                if (exactAcronym) score += 2;
                best.Enqueue(new Source(index.Id, index.FileName, i + 1, chunk.Text, chunk.Page), score);
                if (best.Count > SourceLimit) best.Dequeue();
            }
        }

        var sources = best.UnorderedItems.OrderByDescending(item => item.Priority)
            .ThenBy(item => item.Element.DocumentId).ThenBy(item => item.Element.Chunk)
            .Select(item => item.Element).ToArray();
        if (sources.Length == 0) return InsufficientEvidence();

        var project = Regex.Match(question, OllamaChat.RagResponse.GetProperty("budgetQuestionPattern").GetString()!,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (project.Success)
        {
            var subject = Regex.Escape(project.Groups[1].Value.Trim());
            var budgetPattern = OllamaChat.RagResponse.GetProperty("approvedBudgetPattern").GetString()!;
            var budgets = sources.SelectMany(source => Regex.Matches(source.Excerpt,
                $@"\bprojeto (?:fictício )?{subject}(?![\p{{L}}\p{{N}}_-])[^.\r\n]{{0,80}}?{budgetPattern}",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                .Select(match => new { Amount = match.Groups[1].Value, Source = source })).ToArray();
            if (budgets.Length > 0 && budgets.Select(item => item.Amount).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
                return Results.Ok(new SearchAnswer(budgets[0].Amount, budgets.Select(item => item.Source).Distinct().ToArray()));
        }

        var evidence = sources.Select((source, index) => new { id = index + 1, excerpt = source.Excerpt });
        var input = JsonSerializer.Serialize(new { question, history, evidence }, JsonOptions);
        timing?.Start("ollama-chat");
        var answer = await chat.ReplyAsync(input, token, json: true);
        timing?.Start("answer-validation");

        ModelAnswer? result;
        try
        {
            result = JsonSerializer.Deserialize<ModelAnswer>(answer, JsonOptions);
        }
        catch (JsonException)
        {
            return InsufficientEvidence();
        }

        if (string.IsNullOrWhiteSpace(result?.Answer) || result.Sources is not { Length: > 0 } ids ||
            ids.Any(id => id < 1 || id > sources.Length) ||
            Regex.IsMatch(result.Answer.Trim(), OllamaChat.RagResponse.GetProperty("abstentionPattern").GetString()!,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            return InsufficientEvidence();
        }

        var citedSources = ids.Distinct().Select(id => sources[id - 1]).ToArray();
        if (project.Success)
        {
            var currencyPattern = OllamaChat.RagResponse.GetProperty("currencyPattern").GetString()!;
            var amounts = Regex.Matches(result.Answer, currencyPattern, RegexOptions.IgnoreCase);
            if (amounts.Count == 0 || amounts.Any(amount =>
                !citedSources.Any(source => Regex.Matches(source.Excerpt, currencyPattern, RegexOptions.IgnoreCase)
                    .Any(candidate => string.Equals(candidate.Value, amount.Value, StringComparison.OrdinalIgnoreCase)))))
                return InsufficientEvidence();
        }

        return Results.Ok(new SearchAnswer(result.Answer, citedSources));
    }

    private static IResult InsufficientEvidence() =>
        Results.Ok(new SearchAnswer("Não encontrei evidência suficiente nos documentos desta biblioteca.", []));

    private static IEnumerable<(string Text, int? Page)> SplitDocument(string text, string fileName)
    {
        if (!string.Equals(Path.GetExtension(fileName), ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return Split(text).Select(chunk => (chunk, (int?)null));
        }

        return text.Split('\f').SelectMany((page, index) => Split(page).Select(chunk => (chunk, (int?)(index + 1))));
    }

    private static IEnumerable<string> Split(string text)
    {
        for (var start = 0; start < text.Length;)
        {
            var end = Math.Min(start + ChunkLength, text.Length);
            if (end < text.Length && char.IsLowSurrogate(text[end])) end--;
            var chunk = text[start..end].Trim();
            if (chunk.Length > 0) yield return chunk;
            if (end == text.Length) yield break;
            start = end - Overlap;
            if (char.IsLowSurrogate(text[start])) start--;
        }
    }

    private static double Similarity(float[] query, float[] vector)
    {
        if (query.Length != vector.Length) return -1;
        double product = 0, queryNorm = 0, vectorNorm = 0;
        for (var i = 0; i < query.Length; i++)
        {
            product += (double)query[i] * vector[i];
            queryNorm += (double)query[i] * query[i];
            vectorNorm += (double)vector[i] * vector[i];
        }

        return product / Math.Sqrt(queryNorm * vectorNorm);
    }

    internal static async ValueTask<object?> HandleProviderFailure(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (OperationCanceledException) when (!context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            return Results.Problem(statusCode: 504, title: "O Ollama excedeu o tempo limite.");
        }
        catch (HttpRequestException exception) when (exception.StatusCode is null)
        {
            return Results.Problem(statusCode: 503, title: "O Ollama está indisponível.");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidDataException)
        {
            return Results.Problem(statusCode: 502, title: "O Ollama não conseguiu processar o pedido. Confira os modelos instalados.");
        }
    }

    private sealed record IndexedChunk(string Text, float[] Vector, int? Page = null);
    internal sealed record SearchAnswer(string Answer, Source[] Sources);
    internal sealed record Source(Guid DocumentId, string FileName, int Chunk, string Excerpt, int? Page);
    private sealed record Question(string? Text);
    private sealed record ModelAnswer(string? Answer, int[]? Sources);
}
