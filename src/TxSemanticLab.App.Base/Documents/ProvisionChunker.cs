using System.Globalization;
using System.Text.RegularExpressions;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Documents;

public sealed class ProvisionChunker
{
    public const string Version = "KoreanProvisions/3;" + DocumentHash.NormalizationVersion;
    private static readonly Regex Article = new(@"^제\s*(\d+)\s*조(?:\s*의\s*(\d+))?\s*[(（]([^）)]+)[)）]\s*(.*)$");
    private static readonly Regex Chapter = new(@"^제\s*(\d+)\s*장\s+(.+)$");
    private static readonly Regex Item = new(@"^(\d{1,3})[.)]\s+(.+)$");
    private static readonly Regex Paragraph = new(@"^([①-⑳㉑-㉟㊱-㊿])\s*(.*)$");

    public DocumentSnapshot Build(string documentId, string revision, string fileName, string snapshotId,
        string? previousSnapshotId, string fileHash, string extractorVersion, IReadOnlyList<PdfPageText> pages,
        int? bodyStartPage = null, CancellationToken cancellationToken = default)
    {
        var bodyPolicy = bodyStartPage is null ? "auto" : "explicit:" + bodyStartPage;
        if (pages.Count == 0 || pages.Where((p, i) => p.PageNumber != i + 1).Any())
            throw new DocumentImportException("InvalidPages", "PDF 페이지 번호가 연속된 1기반 번호가 아닙니다.");
        var warnings = new List<string> { "VisualReviewRequired: extracted text is not a verified transcription." };
        warnings.AddRange(pages.Where(p => string.IsNullOrWhiteSpace(p.Text)).Select(p => $"NoText: page {p.PageNumber}; OCR not implemented."));
        var lines = CleanLines(pages, warnings);
        if (bodyStartPage is null)
        {
            var starts = lines.Where(l => Chapter.IsMatch(l.Text) && Chapter.Match(l.Text).Groups[1].Value == "1").ToArray();
            bodyStartPage = starts.LastOrDefault()?.Page ?? 1;
            if (starts.Length > 1) warnings.Add($"RepeatedChapter1: earlier text retained as front matter; body starts at page {bodyStartPage}.");
        }
        if (bodyStartPage < 1 || bodyStartPage > pages.Count)
            throw new ArgumentOutOfRangeException(nameof(bodyStartPage));

        var nodes = new List<Node>();
        var stack = new List<Node>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var root = NewNode(documentId, DocumentChunkKind.Document, null, null, "");
        stack.Add(root);
        string section = "main";
        int supplement = 0;
        Node? currentArticle = null;
        Node? currentParagraph = null;

        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (line.Page < bodyStartPage)
            {
                if (stack.Count == 1) stack.Add(NewNode(documentId + "/front", DocumentChunkKind.FrontMatter, root, null, ""));
                Append(line);
                continue;
            }
            if (stack.Count > 1 && stack[1].Kind == DocumentChunkKind.FrontMatter) stack.RemoveRange(1, stack.Count - 1);
            if (Regex.IsMatch(line.Text, @"^부\s*칙(?:\s*[(（].*)?$"))
            {
                stack.RemoveRange(1, stack.Count - 1);
                section = "supplement/" + ++supplement;
                stack.Add(NewNode(documentId + "/" + section, DocumentChunkKind.Supplement, root, null, ""));
                currentArticle = currentParagraph = null;
                Append(line);
                continue;
            }
            var chapter = Chapter.Match(line.Text);
            if (chapter.Success)
            {
                TrimToSection();
                stack.Add(NewNode(documentId + "/" + section + "/chapter/" + chapter.Groups[1].Value,
                    DocumentChunkKind.Chapter, stack[^1], null, ""));
                currentArticle = currentParagraph = null;
                Append(line);
                continue;
            }
            var article = Article.Match(line.Text);
            if (article.Success)
            {
                while (stack.Count > 1 && stack[^1].Kind is not (DocumentChunkKind.Chapter or DocumentChunkKind.Supplement)) stack.RemoveAt(stack.Count - 1);
                var number = article.Groups[1].Value + (article.Groups[2].Success ? "-" + article.Groups[2].Value : "");
                currentArticle = NewNode(documentId + "/" + section + "/article/" + number,
                    DocumentChunkKind.Article, stack[^1], int.Parse(article.Groups[1].Value, CultureInfo.InvariantCulture), article.Groups[3].Value.Trim());
                stack.Add(currentArticle);
                currentParagraph = null;
                var tail = article.Groups[4];
                Append(new Line(line.Page, line.Text[..tail.Index].TrimEnd()));
                if (tail.Length > 0) ProcessBody(new Line(line.Page, tail.Value));
                continue;
            }
            ProcessBody(line);
        }

        if (!nodes.Any(n => n.Kind == DocumentChunkKind.Article))
            throw new DocumentImportException("NoArticles", "조항을 찾지 못했습니다. 이미지 PDF는 OCR이 필요하며, 문서 구조 또는 본문 시작 페이지를 확인해야 합니다.");

        var chunks = nodes.Select(n => new DocumentChunk(documentId, revision, fileName, snapshotId + ":" + n.Id,
            n.Id, n.Parent is null ? null! : snapshotId + ":" + n.Parent.Id, n.Kind, n.ArticleNo,
            n.ArticleTitle, n == root ? 1 : n.Lines.Min(l => l.Page), n == root ? pages.Count : n.Lines.Max(l => l.Page),
            string.Join("\n", n.Lines.Select(l => l.Text)), DocumentHash.Text(string.Join("\n", n.Lines.Select(l => l.Text))))).ToArray();
        return new DocumentSnapshot(documentId, revision, fileName, snapshotId, previousSnapshotId!, DateTimeOffset.UtcNow,
            fileHash, extractorVersion + ";" + Version + ";policy=" + bodyPolicy + ";body=" + bodyStartPage, bodyStartPage.Value, pages, chunks, warnings);

        Node NewNode(string id, DocumentChunkKind kind, Node? parent, int? articleNo, string title)
        {
            if (!ids.Add(id)) throw new DocumentImportException("DuplicateProvision", "중복 조항 번호가 있습니다. 본문 시작 페이지 또는 문서 구조를 확인하세요.");
            var node = new Node(id, kind, parent, articleNo, title);
            nodes.Add(node);
            return node;
        }
        void Append(Line line) { foreach (var node in stack) node.Lines.Add(line); }
        void TrimToSection()
        {
            while (stack.Count > 1 && stack[^1].Kind != DocumentChunkKind.Supplement) stack.RemoveAt(stack.Count - 1);
        }
        void ProcessBody(Line line)
        {
            if (currentArticle is null) { Append(line); return; }
            var paragraph = Paragraph.Match(line.Text);
            if (paragraph.Success)
            {
                while (stack[^1] != currentArticle) stack.RemoveAt(stack.Count - 1);
                var ordinal = (int)char.GetNumericValue(paragraph.Groups[1].Value[0]);
                currentParagraph = NewNode(currentArticle.Id + "/paragraph/" + ordinal,
                    DocumentChunkKind.Paragraph, currentArticle, currentArticle.ArticleNo, currentArticle.ArticleTitle);
                stack.Add(currentParagraph);
            }
            else if (currentParagraph is null)
            {
                // Unnumbered lead-in is paragraph 0, not an invented statutory paragraph 1.
                currentParagraph = NewNode(currentArticle.Id + "/paragraph/0", DocumentChunkKind.Paragraph,
                    currentArticle, currentArticle.ArticleNo, currentArticle.ArticleTitle);
                stack.Add(currentParagraph);
            }
            var item = Item.Match(line.Text);
            if (item.Success)
            {
                while (stack[^1] != currentParagraph) stack.RemoveAt(stack.Count - 1);
                stack.Add(NewNode(currentParagraph.Id + "/item/" + item.Groups[1].Value, DocumentChunkKind.Item,
                    currentParagraph, currentArticle.ArticleNo, currentArticle.ArticleTitle));
            }
            Append(line);
        }
    }

    private static List<Line> CleanLines(IReadOnlyList<PdfPageText> pages, List<string> warnings)
    {
        var pageLines = pages.Select(p => p.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToArray()).ToArray();
        var mastheads = 0;
        for (var i = 0; i < pageLines.Length; i++)
        {
            var top = pageLines[i].Take(20).ToArray();
            var header = string.Join(" ", top);
            if (!header.Contains("Doc. No.", StringComparison.Ordinal) || !header.Contains("Rev. Date", StringComparison.Ordinal)) continue;
            var pageLine = Array.FindIndex(top, text => Regex.IsMatch(text, @"\b\d+\s+of\s+\d+\b", RegexOptions.IgnoreCase));
            if (pageLine < 0) continue;
            pageLines[i] = pageLines[i].Skip(pageLine + 1).ToArray();
            mastheads++;
        }
        if (mastheads > 0) warnings.Add($"DocumentControlMastheadRemoved: {mastheads} pages; raw page text preserved.");
        var recurring = pageLines.SelectMany(lines => lines.Take(7).Concat(lines.TakeLast(2)).Distinct())
            .GroupBy(s => s).Where(g => g.Count() >= Math.Max(3, (int)Math.Ceiling(pages.Count * .5)))
            .Select(g => g.Key).Where(s => !Chapter.IsMatch(s) && !Article.IsMatch(s)).ToHashSet();
        if (recurring.Count > 0) warnings.Add($"RecurringMarginLinesRemoved: {recurring.Count}; raw page text preserved.");
        return pageLines.SelectMany((lines, page) => lines.Select((text, index) => new { text, index })
            .Where(x => !((x.index < 7 || x.index >= lines.Length - 2) && recurring.Contains(x.text)))
            .Where(x => !Regex.IsMatch(x.text, @"^Page\s*:?\s*\d+\s*(of|/)\s*\d+\s*$", RegexOptions.IgnoreCase))
            .Select(x => new Line(page + 1, x.text))).ToList();
    }

    private sealed record Line(int Page, string Text);
    private sealed record Node(string Id, DocumentChunkKind Kind, Node? Parent, int? ArticleNo, string ArticleTitle)
    {
        public List<Line> Lines { get; } = [];
    }
}
