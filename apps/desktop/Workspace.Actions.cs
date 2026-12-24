using System.IO;
using System.Windows;
using Microsoft.Win32;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;
using Windows.Storage.Streams;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace PrismLocal;
public partial class Workspace
{
    void FindReplace(){
        if(active=="")return;
        var term=Library.Ask(this,"Buscar en "+Path.GetFileName(active),Editor.SelectedText);if(string.IsNullOrEmpty(term))return;
        int at=Editor.Text.IndexOf(term,Editor.CaretOffset,StringComparison.OrdinalIgnoreCase);
        if(at<0)at=Editor.Text.IndexOf(term,StringComparison.OrdinalIgnoreCase);
        if(at<0){Notice("No hay coincidencias.");return;}ShowEditor(true);Editor.Select(at,term.Length);Editor.ScrollToLine(Editor.Document.GetLineByOffset(at).LineNumber);
        var replacement=Library.Ask(this,"Reemplazar coincidencia · cerrar para solo buscar",Editor.SelectedText);
        if(replacement!=null)Editor.SelectedText=replacement;
    }
    void ManageFile(bool delete){
        if(busy||request!=null||!SaveAll())return;
        var d=new OpenFileDialog{InitialDirectory=folder,Title=delete?"Eliminar del proyecto":"Elegir archivo para mover"};if(d.ShowDialog()!=true)return;
        string source=d.FileName;ValidateProjectPath(source);
        string dest;
        if(delete){
            if(MessageBox.Show("¿Mover a la papelera del proyecto?\n"+source,"Prism Local",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            dest=Path.Combine(Meta,"trash",Guid.NewGuid().ToString(),Path.GetRelativePath(folder,source));
        }else{
            var name=Library.Ask(this,"Nueva ruta relativa",Path.GetRelativePath(folder,source));if(string.IsNullOrEmpty(name))return;
            dest=Path.GetFullPath(name,folder);ValidateProjectPath(dest);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.Move(source,dest,false);
        buffers.Remove(source);originals.Remove(source);if(active==source){active="";Editor.Clear();Outline.Items.Clear();ShowEditor(false);}
        if(pdf==source){pdf=delete?"":dest;DisplayPdf();}Refresh();DrawTabs();Notice(dest);
    }
    void ValidateProjectPath(string path){
        CheckDestination(path);foreach(var part in Path.GetRelativePath(folder,path).Split(Path.DirectorySeparatorChar))if(part.StartsWith('.'))throw new IOException("Ruta reservada.");
        for(var item=path;item!=null&&!string.Equals(item,folder,StringComparison.OrdinalIgnoreCase);item=Path.GetDirectoryName(item))
            if((File.Exists(item)||Directory.Exists(item))&&File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Enlace fuera del proyecto.");
    }
    readonly List<string> visualAttachments=new();
    static string VisualData(IRandomAccessStream stream){
        using var input=stream.AsStreamForRead();
        var image=new System.Windows.Media.Imaging.BitmapImage();image.BeginInit();image.DecodePixelWidth=1000;image.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;image.StreamSource=input;image.EndInit();
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));using var bytes=new MemoryStream();encoder.Save(bytes);
        return "data:image/png;base64,"+Convert.ToBase64String(bytes.ToArray());
    }
    async void PickAttachments(){
        if(busy||request!=null)return;
        var d=new OpenFileDialog{Multiselect=true,InitialDirectory=folder,Filter="Documentos e imágenes|*.pdf;*.png;*.jpg;*.jpeg;*.tex;*.bib;*.txt;*.md;*.py;*.c;*.cpp;*.h;*.json;*.log"};
        if(d.ShowDialog()!=true)return;busy=true;
        try{Notice("Leyendo adjuntos con extracción de texto y OCR local…");visualAttachments.Clear();var parts=new List<string>();foreach(var f in d.FileNames){
            if(new FileInfo(f).Length>50_000_000)throw new IOException("Límite de 50 MB por adjunto.");
            var label=Path.GetFileName(f);string value;
            if(Path.GetExtension(f).Equals(".pdf",StringComparison.OrdinalIgnoreCase)){
                using var doc=UglyToad.PdfPig.PdfDocument.Open(f);var n=Library.Ask(this,$"{label} · página de 1 a {doc.NumberOfPages}","1");if(n==null)return;
                if(!int.TryParse(n,out var page)||page<1||page>doc.NumberOfPages)throw new IOException("Página no válida.");
                label+=" · pág. "+page;value=ContentOrderTextExtractor.GetText(doc.GetPage(page));
                if(string.IsNullOrWhiteSpace(value)){
                    var rendered=await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(f));
                    using var p=rendered.GetPage((uint)page-1);using var stream=new InMemoryRandomAccessStream();
                    await p.RenderToStreamAsync(stream,new Windows.Data.Pdf.PdfPageRenderOptions{DestinationWidth=1200});stream.Seek(0);
                    value=await ReadOcr(stream);label+=" (OCR: revisa símbolos y cifras)";}
            }else if(new[]{".png",".jpg",".jpeg"}.Contains(Path.GetExtension(f).ToLowerInvariant())){
                using var stream=await (await StorageFile.GetFileFromPathAsync(f)).OpenReadAsync();
                value=await ReadOcr(stream);label+=" (OCR: revisa símbolos y cifras)";
            }else value=await File.ReadAllTextAsync(f);
            if(string.IsNullOrWhiteSpace(value))throw new IOException("Sin texto legible en "+label);
            var limit=1600/d.FileNames.Length;parts.Add(label+"\n"+value[..Math.Min(limit,value.Length)]);
        }attachment=string.Join("\n\n",parts);Record(new("info","Material local adjunto para el próximo mensaje:\n"+attachment));ShowEditor(false);Notice("Adjuntos preparados · "+attachment.Length+" caracteres. El OCR lee texto, no interpreta diagramas.");}
        catch(Exception ex){Notice(ex.Message);}finally{busy=false;}
    }
    static async Task<string> ReadOcr(IRandomAccessStream stream){
        var decoder=await BitmapDecoder.CreateAsync(stream);
        var engine=OcrEngine.TryCreateFromUserProfileLanguages()??throw new IOException("Windows necesita un idioma OCR instalado.");
        var scale=Math.Min(1d,OcrEngine.MaxImageDimension/(double)Math.Max(decoder.PixelWidth,decoder.PixelHeight));
        using var bitmap=await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,new BitmapTransform{ScaledWidth=(uint)Math.Max(1,decoder.PixelWidth*scale),ScaledHeight=(uint)Math.Max(1,decoder.PixelHeight*scale)},ExifOrientationMode.RespectExifOrientation,ColorManagementMode.DoNotColorManage);
        return (await engine.RecognizeAsync(bitmap)).Text;
    }
}
