using System.IO;
namespace PrismLocal;
public partial class Workspace
{
    async void SubmitDocumentAction(string text){if(!busy&&request==null)await DocumentRequest(text,false);}
    void FindLiterature(){
        if(busy||request!=null)return;
        var term=Library.Ask(this,"Buscar en bibliografía local (.bib)","");if(string.IsNullOrWhiteSpace(term))return;
        Run(()=>{var matches=new List<string>();
            foreach(var path in ProjectFiles(folder).Where(p=>Path.GetExtension(p).Equals(".bib",StringComparison.OrdinalIgnoreCase))){
                ValidateProjectPath(path);if(new FileInfo(path).Length>2_000_000)continue;
                foreach(var entry in System.Text.RegularExpressions.Regex.Split(File.ReadAllText(path),@"(?m)(?=^\s*@\w+\s*\{)"))
                    if(entry.Contains(term,StringComparison.OrdinalIgnoreCase))matches.Add(Path.GetRelativePath(folder,path)+"\n"+entry[..Math.Min(1800,entry.Length)]);
            }
            var result=matches.Count==0?"No se encontraron referencias locales. Internet está desactivado; importa un archivo .bib o adjunta el material.":"Referencias locales, no verificadas en Internet:\n\n"+string.Join("\n\n",matches.Take(8));
            Record(new("assistant",result));attachment=result[..Math.Min(4000,result.Length)];Notice("Búsqueda local terminada.");});
    }
}
