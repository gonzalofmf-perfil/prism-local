using PrismLocal;

using var inference = new LocalInference();
if(args.Contains("--patch-checks")){
    var change=DocumentChange.Parse("""{"message":"Corregir comando","before":"\\sectoin{Resultados}","after":"\\section{Resultados}"}""");
    if(change.Apply(@"\sectoin{Resultados}",true)!=@"\section{Resultados}")throw new Exception("Parche incorrecto");
    try { new DocumentChange("",@"\section{Resultados}",@"\section{Conclusiones}").Apply(@"\section{Resultados}",true);throw new Exception("Aceptó cambio de contenido");}
    catch(IOException){}
    try { change.Apply(@"\sectoin{Resultados}\sectoin{Resultados}",true);throw new Exception("Aceptó coincidencia ambigua");}
    catch(IOException){}
    Console.WriteLine("PASS: sintaxis corregida, cambio de contenido y coincidencias ambiguas rechazados.");return;
}
if(args.Contains("--repair")){
    const string source="\\documentclass{article}\n\\begin{document}\n\\sectoin{Resultados}\nPrueba local.\n\\end{document}";
    var reply=await inference.CompleteAsync([new("system","Devuelve exclusivamente un objeto JSON con cadenas before y after para corregir el fragmento erróneo."),new("user","Corrige el error en el comando de sección.\n"+source)],CancellationToken.None);
    var begin=reply.IndexOf('{');var end=reply.LastIndexOf('}');using var edit=System.Text.Json.JsonDocument.Parse(reply[begin..(end+1)]);
    var before=edit.RootElement.GetProperty("before").GetString()!;
    var after=edit.RootElement.GetProperty("after").GetString()!;
    if(!source.Contains(before)||before.Length==0)throw new Exception("El parche no coincide.");
    var fixedText=source.Replace(before,after);
    if(!fixedText.Contains(@"\section{Resultados}")||fixedText.Contains(@"\sectoin"))throw new Exception("Propuesta incorrecta");
    var dir=Directory.CreateTempSubdirectory("prism-repair-");try{
        var path=Path.Combine(dir.FullName,"main.tex");File.WriteAllText(path,fixedText);
        var info=new System.Diagnostics.ProcessStartInfo(Path.Combine(inference.Root,"LaTeX/tectonic/tectonic.exe")){UseShellExecute=false,WorkingDirectory=dir.FullName};
        info.Environment["TECTONIC_CACHE_DIR"]=Path.Combine(inference.Root,"LaTeX/cache");info.ArgumentList.Add("--only-cached");info.ArgumentList.Add("--untrusted");info.ArgumentList.Add(path);
        using var compile=System.Diagnostics.Process.Start(info)!;await compile.WaitForExitAsync();
        if(compile.ExitCode!=0||!File.Exists(Path.Combine(dir.FullName,"main.pdf")))throw new Exception("Sin PDF");
        Console.WriteLine("PASS: Nemotron corrigió la sección y Tectonic generó el PDF.");
    }finally{dir.Delete(true);}return;
}
if (args.Contains("--chat"))
{
    Console.WriteLine(await inference.CompleteAsync([new("user","¿Cuánto es siete más cinco? Responde solo con el número.")], CancellationToken.None));
    return;
}
Console.WriteLine($"Portable root: {inference.Root}");
try
{
    inference.Validate();
    Console.WriteLine("PASS: configuration, GGUF header and available RAM validated. No model loaded.");
}
catch (InvalidOperationException error) when (error.Message.StartsWith("Memoria insuficiente"))
{
    Console.WriteLine("PASS: insufficient RAM detected before model load.");
    Console.WriteLine(error.Message);
}
// Test configuration validation independently from memory availability.
var original = File.ReadAllText(inference.SettingsPath);
try
{
    var config = System.Text.Json.JsonSerializer.Deserialize<InferenceSettings>(original)!;
    config.Port = 80;
    File.WriteAllText(inference.SettingsPath, System.Text.Json.JsonSerializer.Serialize(config));
    try { inference.Validate(); throw new Exception("Invalid port was accepted"); }
    catch (InvalidOperationException error) when (error.Message.StartsWith("Revisa puerto")) { Console.WriteLine("PASS: invalid port rejected."); }
}
finally { File.WriteAllText(inference.SettingsPath, original); }
