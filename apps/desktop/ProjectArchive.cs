using System.IO;
using System.IO.Compression;
namespace PrismLocal;
public static class ProjectArchive
{
    public static void Export(string folder,string target){
        var files=Files(folder).Where(p=>!Path.GetFullPath(p).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase)).ToArray();
        using var output=new FileStream(target,FileMode.CreateNew);using var zip=new ZipArchive(output,ZipArchiveMode.Create);
        foreach(var file in files)zip.CreateEntryFromFile(file,Path.GetRelativePath(folder,file).Replace('\\','/'),CompressionLevel.Fastest);
    }
    static IEnumerable<string> Files(string folder){
        foreach(var p in Directory.EnumerateFiles(folder))if(!File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))yield return p;
        foreach(var p in Directory.EnumerateDirectories(folder))if(!File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)&&!Path.GetFileName(p).StartsWith('.'))foreach(var f in Files(p))yield return f;
    }
    public static void Import(string archive,string destination){
        if(Directory.Exists(destination))throw new IOException("La carpeta de destino ya existe.");
        using var zip=ZipFile.OpenRead(archive);if(zip.Entries.Count>20000||zip.Entries.Sum(e=>e.Length)>1_000_000_000)throw new IOException("ZIP demasiado grande (máximo 1 GB y 20000 archivos).");
        var prefix=Path.GetFullPath(destination).TrimEnd('\\')+"\\";
        foreach(var e in zip.Entries){var name=e.FullName.Replace('/','\\');var path=Path.GetFullPath(Path.Combine(destination,name));
            if(name.Contains(':')||!path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||(e.ExternalAttributes>>16&0xF000)==0xA000)throw new IOException("El ZIP contiene rutas no permitidas.");}
        Directory.CreateDirectory(destination);zip.ExtractToDirectory(destination,false);
    }
}
