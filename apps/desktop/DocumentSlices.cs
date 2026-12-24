using System.Text.RegularExpressions;
namespace PrismLocal;
public sealed record DocumentSlice(int Offset,string Text,int Line);
public static class DocumentSlices
{
    public static void Validate(string source)
    {
        var lines = source.Count(character => character == '\n') + (source.EndsWith('\n') ? 0 : 1);
        if (lines > 1000) throw new System.IO.IOException("Este perfil admite hasta 1000 líneas por archivo. Divide el proyecto en archivos .tex secundarios.");
    }
    public static List<DocumentSlice> Split(string source){
        Validate(source);var result=new List<DocumentSlice>();int offset=0,line=1;
        while(offset<source.Length){int end=Math.Min(source.Length,offset+1200);if(end<source.Length){var newline=source.LastIndexOf('\n',end-1,end-offset);if(newline>=offset)end=newline+1;}var text=source[offset..end];result.Add(new(offset,text,line));line+=text.Count(c=>c=='\n');offset=end;}return result;
    }
    public static DocumentSlice Select(string source,string instruction,int caret,int? errorLine=null){
        var slices=Split(source);if(slices.Count==0)throw new System.IO.IOException("El archivo está vacío.");
        var explicitLine=Regex.Match(instruction,@"(?i)l[ií]nea\s+(\d+)");int target=errorLine??(explicitLine.Success?int.Parse(explicitLine.Groups[1].Value):0);
        if(target>0&&target<int.MaxValue){
            var lines=Regex.Matches(source,@"[^\n]*\n|[^\n]+$").Cast<Match>().ToArray();int index=Math.Clamp(target-1,0,lines.Length-1),first=errorLine.HasValue?Math.Max(0,index-2):index,last=errorLine.HasValue?Math.Min(lines.Length-1,index+1):index;
            return new(lines[first].Index,source[lines[first].Index..(lines[last].Index+lines[last].Length)],first+1);
        }
        if(target==int.MaxValue)return slices[^1];
        var quoted=Regex.Matches(instruction,"[\"«“]([^\"»”]+)[\"»”]").Select(m=>m.Groups[1].Value).ToArray();
        var words=Regex.Matches(instruction,@"[\p{L}\p{N}_]{4,}").Select(m=>m.Value.ToLowerInvariant()).Where(w=>!new[]{"cambia","modifica","documento","texto","línea","sección","sustituye","reemplaza","quiero","contenido"}.Contains(w)).Distinct().ToArray();
        int Score(DocumentSlice s)=>quoted.Sum(q=>s.Text.Contains(q,StringComparison.OrdinalIgnoreCase)?50:0)+words.Count(w=>s.Text.Contains(w,StringComparison.OrdinalIgnoreCase));
        var best=slices.OrderByDescending(Score).First();return Score(best)>0?best:slices.LastOrDefault(s=>s.Offset<=caret)??slices[0];
    }
    public static (string? File,int? Line,string Detail) Error(string log){
        var match=Regex.Match(log,@"(?im)^\s*error:\s*([^\r\n]+?\.tex):(\d+):\s*([^\r\n]+)");
        if(!match.Success)match=Regex.Match(log,@"(?im)^\s*((?!warning:)[^\r\n]+?\.tex):(\d+):\s*([^\r\n]+)");
        if(match.Success)return(match.Groups[1].Value.Trim(),int.Parse(match.Groups[2].Value),match.Value);
        var line=Regex.Match(log,@"(?i)(?:l\.|line\s+)(\d+)");return(null,line.Success?int.Parse(line.Groups[1].Value):Regex.IsMatch(log,@"(?i)no legal|file ended|emergency stop")?int.MaxValue:null,log.Length>1600?log[^1600..]:log);
    }
}
