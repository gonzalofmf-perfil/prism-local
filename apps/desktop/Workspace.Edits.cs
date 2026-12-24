using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace PrismLocal;
public partial class Workspace
{
    sealed record Replacement(string before,string after);
    async void ProposeEdits(){
        if(request!=null||busy||!SaveAll())return;
        var picker=new OpenFileDialog{InitialDirectory=folder,Multiselect=true,Filter="Fuentes del proyecto|*.tex;*.bib;*.c;*.cpp;*.py;*.h;*.md;*.txt"};
        if(picker.ShowDialog()!=true)return;
        var instruction=Library.Ask(this,"Cambio solicitado para los archivos seleccionados");
        if(string.IsNullOrWhiteSpace(instruction))return;
        request=new();busy=true;BuildButton.IsEnabled=false;RepairButton.IsEnabled=false;var token=request.Token;
        try{
            foreach(var path in picker.FileNames){
                token.ThrowIfCancellationRequested();ValidateProjectPath(path);
                var previous=File.ReadAllText(path,new UTF8Encoding(false,true));var excerpt=previous[..Math.Min(1600,previous.Length)];
                Notice("Revisando "+Path.GetRelativePath(folder,path));Send.Content="Cancelar";
                var raw=await ai.CompleteAsync([new("system",LocalAssistantPolicy.Text+" Devuelve JSON con message, before y after. Usa before y after null si no requiere cambios."),new("user",instruction+"\nArchivo: "+Path.GetFileName(path)+"\n"+excerpt)],token,structured:true);
                var edit=DocumentChange.Parse(raw);
                if(string.IsNullOrEmpty(edit?.before)||edit.after==null||edit.before==edit.after)continue;
                var i=previous.IndexOf(edit.before,StringComparison.Ordinal);if(i<0||previous.LastIndexOf(edit.before,StringComparison.Ordinal)!=i)throw new IOException("El fragmento no coincide de forma única en "+path);
                if(!ReviewProposal(edit))continue;
                token.ThrowIfCancellationRequested();
                if(dirty.Contains(path)||File.ReadAllText(path)!=previous)throw new IOException("El archivo cambió durante la revisión.");
                var backup=Path.Combine(Meta,"history",Path.GetRelativePath(folder,path));Directory.CreateDirectory(backup);File.WriteAllText(Path.Combine(backup,Guid.NewGuid()+".bak"),previous);
                var updated=previous.Remove(i,edit.before.Length).Insert(i,edit.after);Atomic(path,updated);buffers[path]=originals[path]=updated;OpenText(path);
            }
            Notice("Revisión terminada. Pulsa Compilar para actualizar el PDF.");
        }catch(OperationCanceledException) when(token.IsCancellationRequested){Notice("Solicitud cancelada.");}
        catch(Exception ex){Notice(ex.Message);}
        finally{busy=false;request.Dispose();request=null;Send.Content="↑";BuildButton.IsEnabled=true;RepairButton.IsEnabled=true;}
    }
}
