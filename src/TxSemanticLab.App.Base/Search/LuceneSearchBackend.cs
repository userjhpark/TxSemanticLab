using Lucene.Net.Analysis.Core;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Search.Similarities;
using Lucene.Net.Store;
using Lucene.Net.Util;

namespace TxSemanticLab.App.Base.Search;

internal static class LuceneSearchBackend
{
    internal static void Build(string directory, IReadOnlyList<IndexRecord> records, string fingerprint, CancellationToken token)
    {
        using var store = FSDirectory.Open(Path.Combine(directory, "lucene"));
        using var analyzer = new WhitespaceAnalyzer(LuceneVersion.LUCENE_48);
        using var writer = new IndexWriter(store, new IndexWriterConfig(LuceneVersion.LUCENE_48, analyzer)
        {
            OpenMode = OpenMode.CREATE, Similarity = new BM25Similarity()
        });
        foreach (var record in records)
        {
            token.ThrowIfCancellationRequested();
            writer.AddDocument(new Document
            {
                new StringField("id", record.Id, Field.Store.YES),
                new StringField("searchable", record.Searchable ? "1" : "0", Field.Store.NO),
                new TextField("tokens", record.Tokens, Field.Store.NO)
            });
        }
        writer.SetCommitData(new Dictionary<string, string> { ["fingerprint"] = fingerprint });
        writer.Commit();
    }

    internal static void Validate(string directory, string fingerprint, int count)
    {
        using var store = FSDirectory.Open(Path.Combine(directory, "lucene"));
        using var reader = DirectoryReader.Open(store);
        CheckFingerprint(reader, fingerprint);
        if (reader.NumDocs != count) throw new InvalidDataException("Lucene index count mismatch.");
    }

    internal static IReadOnlyList<NativeMatch> Search(IndexGeneration generation, IReadOnlyList<string> tokens, CancellationToken token)
    {
        using var store = FSDirectory.Open(Path.Combine(generation.Directory, "lucene"));
        using var reader = DirectoryReader.Open(store);
        CheckFingerprint(reader, generation.Manifest.CorpusFingerprint);
        var searcher = new IndexSearcher(reader) { Similarity = new BM25Similarity() };
        var query = new BooleanQuery { { new TermQuery(new Term("searchable", "1")), Occur.MUST } };
        foreach (var term in tokens) query.Add(new TermQuery(new Term("tokens", term)), Occur.MUST);
        token.ThrowIfCancellationRequested();
        var hits = searcher.Search(query, 5);
        return hits.ScoreDocs.Select(hit => new NativeMatch(searcher.Doc(hit.Doc).Get("id"), hit.Score)).ToArray();
    }

    private static void CheckFingerprint(DirectoryReader reader, string fingerprint)
    {
        if (!reader.IndexCommit.UserData.TryGetValue("fingerprint", out var stored) || stored != fingerprint)
            throw new InvalidDataException("Lucene corpus fingerprint mismatch.");
    }
}
