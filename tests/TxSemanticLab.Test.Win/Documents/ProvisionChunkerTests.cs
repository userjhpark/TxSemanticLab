using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Documents;

[TestClass]
public sealed class ProvisionChunkerTests
{
    internal static DocumentSnapshot Build(IReadOnlyList<PdfPageText> pages, string snapshot = "v1", int? body = null) =>
        new ProvisionChunker().Build("synthetic", "Rev.1", "synthetic.pdf", snapshot, null, "file-hash", "test-extractor", pages, body);

    [TestMethod]
    public void Hierarchy_PreservesPageSpanningParagraphAndParentContext_AndSeparatesSupplement()
    {
        var snapshot = Build([
            new(1, "제1장 일반\n제1조 (가상 휴가)\n① 신청한 경우에만 유급이다.\n1. 가상 사건: 4일"),
            new(2, "사전에 승인을 받아야 한다.\n② 별도의 예외 조건이다.\n제2조 (가상 조항)\n별도 내용\n부 칙\n제1조 (시행일)\n가상 시행일")]);
        var article = snapshot.Chunks.Single(c => c.ProvisionId == "synthetic/main/article/1");
        var paragraph = snapshot.Chunks.Single(c => c.ProvisionId.EndsWith("main/article/1/paragraph/1", StringComparison.Ordinal));
        var item = snapshot.Chunks.Single(c => c.Kind == DocumentChunkKind.Item);
        Assert.AreEqual(1, article.PageStart);
        Assert.AreEqual(2, article.PageEnd);
        Assert.AreEqual(2, item.PageEnd);
        Assert.AreEqual(paragraph.ChunkId, item.ParentChunkId);
        Assert.AreEqual(article.ChunkId, paragraph.ParentChunkId);
        StringAssert.Contains(paragraph.Content, "신청한 경우에만 유급");
        StringAssert.Contains(article.Content, "별도의 예외");
        StringAssert.Contains(item.Content, "사전에 승인을");
        Assert.AreEqual(3, snapshot.Chunks.Count(c => c.Kind == DocumentChunkKind.Article));
        Assert.AreEqual(1, snapshot.Chunks.Count(c => c.ProvisionId == "synthetic/supplement/1/article/1"));
        Assert.IsTrue(snapshot.Chunks.All(c => c.ParentChunkId is null || snapshot.Chunks.Any(p => p.ChunkId == c.ParentChunkId)));
    }

    [TestMethod]
    public void RepeatedTocHeaders_AreFrontMatter_InsteadOfDuplicateBodyArticles()
    {
        var snapshot = Build([new(1, "목차\n제1장 일반\n제1조 (가상 제목)\n제2조 (가상 제목)"),
            new(2, "제1장 일반\n제1조 (가상 제목)\n본문\n제2조 (가상 제목)\n본문")]);
        Assert.AreEqual(2, snapshot.BodyStartPage);
        Assert.AreEqual(2, snapshot.Chunks.Count(c => c.Kind == DocumentChunkKind.Article));
        Assert.IsTrue(snapshot.Chunks.Any(c => c.Kind == DocumentChunkKind.FrontMatter));
        Assert.IsTrue(snapshot.Warnings.Any(w => w.StartsWith("RepeatedChapter1", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void StableProvisionIds_DifferFromVersionSpecificChunkIds_AndUnnumberedLeadInIsZero()
    {
        PdfPageText[] pages = [new(1, "제1조의2 (가상 제목) 본문 첫 문장\n1. 가상 항목")];
        var first = Build(pages);
        var second = Build(pages, "v2");
        CollectionAssert.AreEqual(first.Chunks.Select(c => c.ProvisionId).ToArray(), second.Chunks.Select(c => c.ProvisionId).ToArray());
        CollectionAssert.AreEqual(first.Chunks.Select(c => c.ContentHash).ToArray(), second.Chunks.Select(c => c.ContentHash).ToArray());
        Assert.AreNotEqual(first.Chunks[0].ChunkId, second.Chunks[0].ChunkId);
        Assert.IsTrue(first.Chunks.Any(c => c.ProvisionId.EndsWith("article/1-2/paragraph/0", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void DuplicateArticles_AndImageOnlyDocuments_AreRejected()
    {
        var duplicate = Assert.ThrowsExactly<DocumentImportException>(() => Build([new(1, "제1조 (가상)\n본문\n제1조 (중복)\n본문")]));
        Assert.AreEqual("DuplicateProvision", duplicate.Code);
        var empty = Assert.ThrowsExactly<DocumentImportException>(() => Build([new(1, "")]));
        Assert.AreEqual("NoArticles", empty.Code);
    }

    [TestMethod]
    public void BlankPages_AreRetainedAndWarned_AndBodyOverrideIsChecked()
    {
        var snapshot = Build([new(1, ""), new(2, "제1조 (가상)\n본문")], body: 2);
        Assert.HasCount(2, snapshot.Pages);
        Assert.IsTrue(snapshot.Warnings.Any(w => w.StartsWith("NoText: page 1", StringComparison.Ordinal)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Build([new(1, "제1조 (가상)")], body: 2));
    }

    [TestMethod]
    public void SplitMasthead_DoesNotExtendPreviousArticleOntoTheNextPage()
    {
        var snapshot = Build([new(1, "제1조 (가상 첫째)\n첫 페이지에서 끝난다."),
            new(2, "Document Doc. No.\nRev. No.\nRev. Date\nPage\n:\n7\n2025.03.01\n2 of 2 표준명\n제2조 (가상 둘째)\n다음 페이지의 조항이다.")]);
        var first = snapshot.Chunks.Single(c => c.ProvisionId.EndsWith("/main/article/1", StringComparison.Ordinal));
        Assert.AreEqual(1, first.PageEnd);
        Assert.IsTrue(snapshot.Pages[1].Text.Contains("Doc. No.", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ContentHash_NormalizesWhitespaceAndUnicode_WithoutHidingChangedNumbers()
    {
        Assert.AreEqual(DocumentHash.Text("가상\r\n 규정  4일"), DocumentHash.Text("가상 규정 4일"));
        Assert.AreEqual(DocumentHash.Text("가"), DocumentHash.Text("\u1100\u1161"));
        Assert.AreNotEqual(DocumentHash.Text("가상 규정 4일"), DocumentHash.Text("가상 규정 5일"));
    }
}
