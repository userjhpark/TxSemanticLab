using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PDFiumCore;

namespace TxSemanticLab.App.Win.Controls;

internal sealed class PdfiumPageView : UserControl
{
    private static readonly object NativeLock = new();
    private static bool initialized;
    private FpdfDocumentT? document;
    private GCHandle pinned;
    private readonly NumericUpDown page = new() { Minimum = 1, Maximum = 1, Width = 65, Enabled = false, AccessibleName = "PDF 물리 페이지" };
    private readonly ComboBox zoom = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 78, AccessibleName = "PDF 확대" };
    private readonly Label count = new() { AutoSize = true, Padding = new Padding(0, 4, 3, 0) };
    private readonly PictureBox picture = new() { SizeMode = PictureBoxSizeMode.AutoSize, BackColor = Color.White };
    private readonly Panel scroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.DimGray };
    private bool updating;
    internal int PageCount { get; private set; }
    internal int CurrentPage => PageCount == 0 ? 0 : (int)page.Value;
    internal Size RenderedSize => picture.Image?.Size ?? Size.Empty;

    internal PdfiumPageView()
    {
        Dock = DockStyle.Fill;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 35, WrapContents = false, Padding = new Padding(3) };
        var previous = new Button { Text = "이전", Width = 50 }; var next = new Button { Text = "다음", Width = 50 };
        previous.Click += (_, _) => { if (CurrentPage > 1) GoToPage(CurrentPage - 1); };
        next.Click += (_, _) => { if (CurrentPage < PageCount) GoToPage(CurrentPage + 1); };
        zoom.Items.AddRange(["맞춤", "100%", "150%", "200%"]); zoom.SelectedIndex = 0;
        bar.Controls.AddRange([previous, new Label { Text = "물리 페이지", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, page, count, next, zoom]);
        scroll.Controls.Add(picture); Controls.Add(scroll); Controls.Add(bar);
        page.ValueChanged += (_, _) => { if (!updating) RenderPage(); };
        zoom.SelectedIndexChanged += (_, _) => RenderPage();
        scroll.Resize += (_, _) => { if (zoom.SelectedIndex == 0 && !updating) RenderPage(); };
    }

    internal void Open(byte[] bytes, int firstPage, int expectedLastPage)
    {
        lock (NativeLock)
        {
            ClearDocument();
            if (!initialized) { fpdfview.FPDF_InitLibrary(); initialized = true; }
            try
            {
                pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                document = fpdfview.FPDF_LoadMemDocument64(pinned.AddrOfPinnedObject(), (ulong)bytes.Length, null);
                if (document is null || document.__Instance == IntPtr.Zero) throw new InvalidDataException("PDFium 문서를 열지 못했습니다.");
                PageCount = fpdfview.FPDF_GetPageCount(document);
                if (firstPage < 1 || expectedLastPage < firstPage || expectedLastPage > PageCount) throw new InvalidDataException("PDF 원문 페이지와 출처 범위가 다릅니다.");
                updating = true;
                page.Maximum = PageCount; page.Value = firstPage; page.Enabled = true; count.Text = "/ " + PageCount;
                updating = false; RenderPage();
            }
            catch { updating = false; ClearDocument(); throw; }
        }
    }
    internal void GoToPage(int oneBasedPage)
    {
        if (oneBasedPage < 1 || oneBasedPage > PageCount) throw new ArgumentOutOfRangeException(nameof(oneBasedPage));
        if ((int)page.Value == oneBasedPage) RenderPage(); else page.Value = oneBasedPage;
        scroll.AutoScrollPosition = Point.Empty;
    }
    private void RenderPage()
    {
        if (document is null || PageCount == 0 || updating) return;
        lock (NativeLock)
        {
            var nativePage = fpdfview.FPDF_LoadPage(document, (int)page.Value - 1);
            if (nativePage is null || nativePage.__Instance == IntPtr.Zero) throw new InvalidDataException("PDFium 페이지를 열지 못했습니다.");
            try
            {
                var widthPoints = fpdfview.FPDF_GetPageWidthF(nativePage); var heightPoints = fpdfview.FPDF_GetPageHeightF(nativePage);
                if (widthPoints <= 0 || heightPoints <= 0) throw new InvalidDataException("PDF 페이지 크기가 올바르지 않습니다.");
                var scale = zoom.SelectedIndex switch { 2 => 1.5, 3 => 2, _ => 1 };
                var width = zoom.SelectedIndex == 0 ? Math.Clamp(scroll.ClientSize.Width - 22, 320, 1800) : (int)(widthPoints * 96 / 72 * scale);
                var height = (int)Math.Round(width * heightPoints / widthPoints);
                if (width > 5000 || height > 10000 || (long)width * height > 24_000_000) throw new InvalidDataException("PDF 페이지 렌더링 크기 제한을 넘었습니다.");
                var bitmap = fpdfview.FPDFBitmapCreate(width, height, 1);
                if (bitmap is null || bitmap.__Instance == IntPtr.Zero) throw new InvalidDataException("PDFium 비트맵 생성에 실패했습니다.");
                try
                {
                    fpdfview.FPDFBitmapFillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                    fpdfview.FPDF_RenderPageBitmap(bitmap, nativePage, 0, 0, width, height, 0, 1);
                    using var buffer = new Bitmap(width, height, fpdfview.FPDFBitmapGetStride(bitmap), PixelFormat.Format32bppArgb, fpdfview.FPDFBitmapGetBuffer(bitmap));
                    var image = new Bitmap(buffer);
                    var old = picture.Image; picture.Image = image; old?.Dispose();
                }
                finally { fpdfview.FPDFBitmapDestroy(bitmap); }
            }
            finally { fpdfview.FPDF_ClosePage(nativePage); }
        }
    }
    internal string PixelHash()
    {
        if (picture.Image is null) return "";
        using var bytes = new MemoryStream(); picture.Image.Save(bytes, ImageFormat.Png);
        return App.Base.Documents.DocumentHash.Bytes(bytes.ToArray());
    }
    internal string ReadSyntheticPageTextForVerification()
    {
        if (document is null) return "";
        lock (NativeLock)
        {
            var p = fpdfview.FPDF_LoadPage(document, CurrentPage - 1);
            try
            {
                var text = fpdf_text.FPDFTextLoadPage(p);
                try
                {
                    var count = Math.Min(fpdf_text.FPDFTextCountChars(text), 10000);
                    if (count <= 0) return "";
                    var buffer = new ushort[count + 1];
                    var length = fpdf_text.FPDFTextGetText(text, 0, count, ref buffer[0]);
                    return System.Text.Encoding.Unicode.GetString(MemoryMarshal.AsBytes(buffer.AsSpan(0, Math.Max(0, length - 1))));
                }
                finally { fpdf_text.FPDFTextClosePage(text); }
            }
            finally { fpdfview.FPDF_ClosePage(p); }
        }
    }
    internal void ClearDocument()
    {
        lock (NativeLock)
        {
            updating = true;
            if (document is not null && document.__Instance != IntPtr.Zero) fpdfview.FPDF_CloseDocument(document);
            document = null; if (pinned.IsAllocated) pinned.Free();
            var old = picture.Image; picture.Image = null; old?.Dispose();
            PageCount = 0; page.Enabled = false; page.Value = 1; count.Text = ""; updating = false;
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) ClearDocument(); base.Dispose(disposing); }
}
