using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrismLocal;

public sealed record DocumentChange(string message, string? before, string? after)
{
    public DocumentChange AsInsertion(){
        if(after==null)return this;
        var content=after.Trim();
        if(content.StartsWith(@"\begin{document}",StringComparison.Ordinal))content=content[@"\begin{document}".Length..].TrimStart();
        if(content.Contains(@"\documentclass")||content.Contains(@"\end{document}"))throw new IOException("La inserción debe incluir solo el contenido nuevo, sin cabecera ni cierre del documento.");
        return new(message,@"\begin{document}",@"\begin{document}"+"\n"+content+"\n");
    }
    public static DocumentChange Parse(string response)
    {
        int first=response.IndexOf('{'),last=response.LastIndexOf('}');
        if(first<0||last<first)throw new IOException("La IA no devolvió una propuesta válida. El documento se conserva.");
        var json=response[first..(last+1)];
        try { return JsonSerializer.Deserialize<DocumentChange>(json)??throw new IOException("Respuesta vacía."); }
        catch(JsonException)
        {
            throw new IOException("La IA devolvió una propuesta incompleta o con formato incorrecto. El documento se conserva. Pide un cambio por secciones.");
        }
    }

    public string Apply(string source,bool syntaxOnly)
    {
        if(string.IsNullOrEmpty(before)||after==null)throw new IOException("La IA no propuso ningún cambio aplicable.");
        int position=source.IndexOf(before,StringComparison.Ordinal);
        if(position<0||position!=source.LastIndexOf(before,StringComparison.Ordinal))
            throw new IOException("La propuesta no coincide de forma única con el documento.");
        if(syntaxOnly&&(Content(before)!=Content(after)||ProtectedSyntax(before)!=ProtectedSyntax(after)))
            throw new IOException("La propuesta cambia texto del documento y ha sido rechazada. Revisa el registro.");
        var result=source.Remove(position,before.Length).Insert(position,after);
        foreach(var boundary in new[]{@"\begin{document}",@"\end{document}"})
            if(source.Contains(boundary,StringComparison.Ordinal)&&!result.Contains(boundary,StringComparison.Ordinal))
                throw new IOException("La propuesta elimina "+boundary+". Debe conservar los límites del documento LaTeX.");
        foreach(var boundary in new[]{@"\begin{document}",@"\end{document}"})
            if(source.Split(boundary).Length==2&&result.Split(boundary).Length!=2)
                throw new IOException("La propuesta duplica "+boundary+". Usa un fragmento mínimo sin copiar el resto del documento.");
        int body=result.IndexOf(@"\begin{document}",StringComparison.Ordinal);
        if(body>=0&&Regex.IsMatch(result[..body],@"\\(?:maketitle|tableofcontents|section)\b"))
            throw new IOException("La propuesta coloca contenido antes de begin{document}. Inserta la portada mediante titlepage después de begin{document}.");
        return result;
    }

    // Conservative check: command names and syntax delimiters may change, literal content must match.
    static string Content(string value)
    {
        value=Regex.Replace(value,@"(?m)^[ \t]*(?:begin|end)\{document\}[ \t]*\r?$","");
        value=Regex.Replace(value,@"\\(?:begin|end)\s*\{[^}]+\}","");
        value=Regex.Replace(value,@"\\[a-zA-Z@]+\*?","");
        value=Regex.Replace(value,@"[{}\\$]","");
        return Regex.Replace(value,@"\s+"," ").Trim();
    }

    static string ProtectedSyntax(string value) =>
        string.Join("\n", Regex.Matches(value, @"(?m)(?<!\\)%[^\r\n]*|\\(?:iffalse|iftrue|fi|else|endinput|includeonly|excludecomment|phantom|hphantom|vphantom|renewcommand|let)\b")
            .Select(match => match.Value));
}
