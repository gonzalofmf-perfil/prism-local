using System.Text.RegularExpressions;
namespace PrismLocal;
public static class LatexIndexEditor
{
    public static DocumentChange? TryPropose(string source,string instruction){
        if(Regex.IsMatch(instruction,@"(?i)\b(crea\w*|haz\w*|genera\w*|redacta\w*)\b"))return null;
        if(!Regex.IsMatch(instruction,@"(?i)\b[ií]ndice\b")||!Regex.IsMatch(instruction,@"(?i)separad|otra p[aá]gina|primero|principio|interactiv|enlac|clic"))return null;
        const string begin=@"\begin{document}";int start=source.IndexOf(begin,StringComparison.Ordinal);if(start<0)return null;
        var changed=Regex.Replace(source,@"\\tableofcontents\b\s*(?:\\(?:clearpage|newpage)\b)?","");
        bool brokenClose=!source.Contains(@"\end{document}")&&Regex.IsMatch(source,@"(?m)^[ \t]*end\{document\}[ \t]*\r?$");
        if(brokenClose)changed=Regex.Replace(changed,@"(?m)^([ \t]*)end\{document\}([ \t]*\r?)$",m=>m.Groups[1].Value+@"\end{document}"+m.Groups[2].Value);
        changed=changed.Replace(begin,begin+"\n\\tableofcontents\n\\clearpage\n",StringComparison.Ordinal);
        if(Regex.IsMatch(instruction,@"(?i)interactiv|enlac|clic|si le doy")){
            var preamble=changed[..changed.IndexOf(begin,StringComparison.Ordinal)];
            if(!Regex.IsMatch(preamble,@"\\usepackage(?:\[[^\]]*\])?\{[^}]*\bhyperref\b[^}]*\}"))changed=changed.Replace(begin,"\\usepackage[hidelinks]{hyperref}\n"+begin,StringComparison.Ordinal);
        }
        return new("Índice al principio y separado mediante salto de página; enlaces internos con hyperref si se solicitaron. El texto y las secciones se conservan."+(brokenClose?" También se corrige la barra ausente del cierre end{document}.":""),source,changed);
    }
}
