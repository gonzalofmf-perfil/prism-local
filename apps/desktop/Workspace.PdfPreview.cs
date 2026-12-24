using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace PrismLocal;

public partial class Workspace
{
    const string PreviewHost = "prism-preview.local";
    const string PdfDataHost = "prism-document.local";
    SyncTexMap? sourceMap;
    string? previewUrl;
    string? pdfDataUrl;

    void ConfigurePdfPreview()
    {
        var core = Viewer.CoreWebView2;
        var assets = Path.Combine(AppContext.BaseDirectory, "PdfPreview");
        if (File.Exists(Path.Combine(assets, "index.html")))
        {
            core.SetVirtualHostNameToFolderMapping(PreviewHost, assets, CoreWebView2HostResourceAccessKind.DenyCors);
            core.AddWebResourceRequestedFilter($"https://{PdfDataHost}/*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, args) =>
            {
                if (args.Request.Uri != pdfDataUrl)
                {
                    args.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                    return;
                }
                try
                {
                    var stream = File.Open(pdf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    args.Response = core.Environment.CreateWebResourceResponse(stream, 200, "OK",
                        $"Content-Type: application/pdf\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: https://{PreviewHost}");
                }
                catch (IOException)
                {
                    args.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                }
            };
            core.WebMessageReceived += PreviewMessage;
        }
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.NavigationStarting += (_, args) => args.Cancel = args.Uri != "about:blank" && args.Uri != previewUrl &&
            !(Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) && uri.IsFile &&
            string.Equals(uri.LocalPath, pdf, StringComparison.OrdinalIgnoreCase));
    }

    string? SyncArchive(string path)
    {
        var relative = Path.GetRelativePath(folder, path);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return null;
        return Path.Combine(Meta, "pdf-sync", relative + ".gz");
    }

    void StorePdfSync(string compiledPdf, string projectPdf, string buildRoot)
    {
        try
        {
            if (SyncArchive(projectPdf) is { } sidecar)
                SyncTexMap.Store(compiledPdf, projectPdf, buildRoot, sidecar);
        }
        catch (IOException) { /* PDF publication also works without a source map. */ }
        catch (UnauthorizedAccessException) { }
    }

    void DisplayPdf()
    {
        if (Viewer.CoreWebView2 == null) return;
        var exists = File.Exists(pdf);
        Viewer.Visibility = exists ? Visibility.Visible : Visibility.Hidden;
        sourceMap = null;
        previewUrl = pdfDataUrl = null;
        if (!exists) return;
        try
        {
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, "PdfPreview", "index.html")) &&
                SyncArchive(pdf) is { } sidecar)
                sourceMap = SyncTexMap.Read(pdf, sidecar);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        if (sourceMap == null)
        {
            ShowNativePdf();
            return;
        }
        var revision = Guid.NewGuid().ToString("N");
        previewUrl = $"https://{PreviewHost}/index.html?revision={revision}";
        pdfDataUrl = $"https://{PdfDataHost}/document.pdf?revision={revision}";
        Viewer.Source = new Uri(previewUrl);
    }

    void ShowNativePdf()
    {
        var uri = new Uri(pdf);
        if (Viewer.Source?.AbsoluteUri == uri.AbsoluteUri) Viewer.Reload();
        else Viewer.Source = uri;
    }

    void PreviewMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (args.Source != previewUrl || sourceMap == null) return;
        try
        {
            using var json = JsonDocument.Parse(args.WebMessageAsJson);
            var message = json.RootElement;
            if (message.GetProperty("type").GetString() == "preview-error")
            {
                sourceMap = null;
                previewUrl = pdfDataUrl = null;
                ShowNativePdf();
                Notice("El visor sincronizado no pudo abrir el PDF.");
                return;
            }
            if (message.GetProperty("type").GetString() != "source-location" ||
                !message.GetProperty("page").TryGetInt32(out var page) ||
                !message.GetProperty("x").TryGetDouble(out var x) ||
                !message.GetProperty("y").TryGetDouble(out var y) ||
                !double.IsFinite(x) || !double.IsFinite(y)) return;
            var text = message.GetProperty("text").GetString() ?? "";
            JumpFromPdf(page, x, y, text[..Math.Min(text.Length, 160)]);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Notice("No se pudo localizar el código de esa parte del PDF.");
        }
    }

    bool JumpFromPdf(int page, double x, double y, string selectedText)
    {
        if (sourceMap?.Find(page, x, y) is not { } target) return false;
        var path = Path.GetFullPath(target.File, folder);
        ValidateProjectPath(path);
        if (!File.Exists(path)) return false;
        if (!string.Equals(path, active, StringComparison.OrdinalIgnoreCase))
            OpenTextCore(path, focusEditor: false);
        var lineNumber = Math.Clamp(target.Line, 1, Editor.Document.LineCount);
        if (!string.IsNullOrWhiteSpace(selectedText))
        {
            var text = SearchText(selectedText);
            if (text.Length >= 4)
            {
                // SyncTeX can tag a paragraph with its closing line. PDF selection helps refine that position.
                var match = Enumerable.Range(1, Editor.Document.LineCount)
                    .OrderBy(line => Math.Abs(line - lineNumber))
                    .FirstOrDefault(line => SearchText(Editor.Document.GetText(Editor.Document.GetLineByNumber(line)))
                        .Contains(text, StringComparison.OrdinalIgnoreCase));
                if (match > 0) lineNumber = match;
            }
        }
        var targetLine = Editor.Document.GetLineByNumber(lineNumber);
        Editor.CaretOffset = targetLine.Offset;
        Editor.Select(targetLine.Offset, targetLine.Length);
        Editor.ScrollToLine(lineNumber);
        Notice($"{target.File} · línea {lineNumber}");
        return true;
    }

    static string SearchText(string value) =>
        Regex.Replace(Regex.Replace(value, @"\\[A-Za-z]+\*?|[{}\\\u00ad]", ""), @"\s+", " ").Trim();
}
