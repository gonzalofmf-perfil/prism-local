using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
namespace PrismLocal;
public partial class Workspace
{
    void ProjectActions(object s,RoutedEventArgs e)=>Menu(Project,("Exportar proyecto ZIP…",ExportProject),("Abrir o crear proyecto…",()=>ProjectMenu(s,e)),("Volver a Mis proyectos",Close));
    record Diagnostic(string File,int Line,string Message){public override string ToString()=>File+":"+Line+" · "+Message;}
    void RefreshDiagnostics(){
        Diagnostics.Items.Clear();BuildLog.Text=log;
        foreach(Match m in Regex.Matches(log,@"(?m)(?:error:\s*)?([^\r\n:]+\.tex):(\d+):\s*([^\r\n]+)"))
            if(int.TryParse(m.Groups[2].Value,out var line))Diagnostics.Items.Add(new Diagnostic(m.Groups[1].Value.Trim(),line,m.Groups[3].Value));
    }
    void DiagnosticSelected(object s,SelectionChangedEventArgs e){if(Diagnostics.SelectedItem is not Diagnostic d)return;Run(()=>{
        var path=Path.GetFullPath(d.File,folder);ValidateProjectPath(path);if(!File.Exists(path))return;OpenText(path);var line=Math.Clamp(d.Line,1,Editor.Document.LineCount);Editor.ScrollToLine(line);Editor.CaretOffset=Editor.Document.GetLineByNumber(line).Offset;Editor.Focus();
    });}
    void ExportProject(){if(!SaveAll())return;var d=new SaveFileDialog{Filter="Proyecto ZIP|*.zip",FileName=Path.GetFileName(folder)+".zip"};if(d.ShowDialog()!=true)return;
        var temporary=d.FileName+"."+Guid.NewGuid()+".tmp";try{ProjectArchive.Export(folder,temporary);File.Move(temporary,d.FileName,true);Notice("Proyecto exportado: "+d.FileName);}finally{File.Delete(temporary);}}
    void DownloadPdf(object s,RoutedEventArgs e)=>Run(()=>{if(!File.Exists(pdf))throw new IOException("Compila primero el documento.");var d=new SaveFileDialog{Filter="Documento PDF|*.pdf",FileName=Path.GetFileName(pdf)};if(d.ShowDialog()==true&&!Path.GetFullPath(pdf).Equals(Path.GetFullPath(d.FileName),StringComparison.OrdinalIgnoreCase)){File.Copy(pdf,d.FileName,true);Notice("PDF guardado: "+d.FileName);}});
    void WordCount(){var text=Regex.Replace(Editor.Text,@"(?m)%.*$|\\[A-Za-z@]+\*?", " ");Notice("Recuento aproximado: "+Regex.Matches(text,@"\b[\p{L}\p{N}]+\b").Count+" palabras · "+Editor.Document.LineCount+" líneas · "+Editor.Text.Length+" caracteres. Incluye argumentos LaTeX.");}
}
