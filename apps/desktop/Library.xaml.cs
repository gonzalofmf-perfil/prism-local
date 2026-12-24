using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace PrismLocal;
public partial class Library : Window
{
    public sealed record Entry(string Path,string Group);
    public sealed class Catalog { public List<string> Groups {get;set;}=[]; public List<Entry> Projects {get;set;}=[]; }
    readonly string root, catalogFile;
    Catalog catalog=new();
    public Library(){
        InitializeComponent();Appearance.Apply(this);using var ai=new LocalInference();root=ai.Root;catalogFile=Path.Combine(root,"Data/settings/projects.json");
        try{if(File.Exists(catalogFile))catalog=JsonSerializer.Deserialize<Catalog>(File.ReadAllText(catalogFile))??new();
            Directory.CreateDirectory(Path.Combine(root,"Projects"));
            foreach(var p in Directory.GetDirectories(Path.Combine(root,"Projects")))Register(p);
            Refresh();
        }catch(Exception ex){Status.Text=ex.Message;}
    }
    string Full(Entry entry)=>Path.GetFullPath(entry.Path,root);
    void Register(string path){if(!catalog.Projects.Any(e=>Full(e).Equals(path,StringComparison.OrdinalIgnoreCase)))catalog.Projects.Add(new(Path.GetRelativePath(root,path),SelectedGroup()));}
    string SelectedGroup()=>(Tree.SelectedItem as TreeViewItem)?.Tag switch{string g=>g,Entry p=>p.Group,_=>""};
    void Refresh(){
        var tmp=catalogFile+".tmp";File.WriteAllText(tmp,JsonSerializer.Serialize(catalog));File.Move(tmp,catalogFile,true);Tree.Items.Clear();
        foreach(var group in catalog.Groups.Prepend("")){
            var items=Tree.Items;if(group!=""){var node=new TreeViewItem{Header=group,Tag=group};items.Add(node);items=node.Items;}
            foreach(var p in catalog.Projects.Where(p=>p.Group==group).OrderBy(p=>p.Path))items.Add(new TreeViewItem{Header=Path.GetFileName(Full(p)),Tag=p,ToolTip=Full(p)});
        }
    }
    internal static string? Ask(Window owner,string title,string initial=""){
        var w=new Window{Title=title,Owner=owner,Width=420,Height=145,WindowStartupLocation=WindowStartupLocation.CenterOwner};var panel=new StackPanel{Margin=new Thickness(12)};var input=new TextBox{Text=initial};var ok=new Button{Content="Aceptar",IsDefault=true,Margin=new Thickness(0,8,0,0)};ok.Click+=(_,_)=>w.DialogResult=true;panel.Children.Add(input);panel.Children.Add(ok);w.Content=panel;w.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};return w.ShowDialog()==true?input.Text.Trim():null;
    }
    void Run(Action a){try{a();}catch(Exception ex){Status.Text=ex.Message;}}
    void ThemeMenu(object s,RoutedEventArgs e)=>Appearance.Choose(this);
    void Create(object s,RoutedEventArgs e)=>Run(()=>{var n=Ask(this,"Nombre del proyecto");if(string.IsNullOrEmpty(n))return;if(Path.GetFileName(n)!=n||n.IndexOfAny(Path.GetInvalidFileNameChars())>=0||n.EndsWith('.'))throw new IOException("Nombre no válido.");var p=Path.Combine(root,"Projects",n);if(Directory.Exists(p))throw new IOException("Ese proyecto ya existe.");Directory.CreateDirectory(p);File.WriteAllText(Path.Combine(p,"main.tex"),"\\documentclass{article}\n\\begin{document}\n\\section{Introducción}\n\\end{document}\n");Register(p);Refresh();Launch(p);});
    void Import(object s,RoutedEventArgs e)=>Run(()=>{var d=new OpenFolderDialog();if(d.ShowDialog()!=true)return;Register(d.FolderName);Refresh();Launch(d.FolderName);});
    void ImportZip(object s,RoutedEventArgs e)=>Run(()=>{var d=new OpenFileDialog{Filter="Proyecto ZIP|*.zip"};if(d.ShowDialog()==true)ImportPath(d.FileName);});
    void ImportPath(string path){
        if(Directory.Exists(path)){Register(path);Refresh();Launch(path);return;}
        if(!Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase))throw new IOException("Arrastra una carpeta o un ZIP.");
        var dest=Path.Combine(root,"Projects",Path.GetFileNameWithoutExtension(path)+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        ProjectArchive.Import(path,dest);
        var main=Directory.GetFiles(dest,"*.tex",SearchOption.AllDirectories).OrderBy(f=>f.Count(c=>c==Path.DirectorySeparatorChar)).FirstOrDefault();
        if(main==null)throw new IOException("ZIP importado, pero no contiene archivos .tex: "+dest);
        var project=File.Exists(Path.Combine(dest,"main.tex"))?dest:Path.GetDirectoryName(main)!;Register(project);Refresh();Launch(project);
    }
    void DropProject(object s,DragEventArgs e)=>Run(()=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] paths&&paths.Length>0)ImportPath(paths[0]);});
    void DragProject(object s,DragEventArgs e){e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
    void Group(object s,RoutedEventArgs e)=>Run(()=>{var n=Ask(this,"Nombre de la carpeta");if(!string.IsNullOrWhiteSpace(n)&&!catalog.Groups.Contains(n)){catalog.Groups.Add(n);Refresh();}});
    void Move(object s,RoutedEventArgs e)=>Run(()=>{if((Tree.SelectedItem as TreeViewItem)?.Tag is not Entry p){Status.Text="Selecciona un proyecto.";return;}var menu=new ContextMenu();foreach(var g in catalog.Groups.Prepend("")){var item=new MenuItem{Header=g==""?"Mis proyectos":g};item.Click+=(_,_)=>Run(()=>{catalog.Projects[catalog.Projects.IndexOf(p)]=p with{Group=g};Refresh();});menu.Items.Add(item);}menu.IsOpen=true;});
    void Launch(string path){if(!Directory.Exists(path))throw new DirectoryNotFoundException(path);var w=new Workspace(path);w.Closed+=(_,_)=>Show();w.Show();Hide();}
    void Open(object s,MouseButtonEventArgs e)=>Selected();
    void Key(object s,KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Enter)Selected();}
    void Selected(){if((Tree.SelectedItem as TreeViewItem)?.Tag is Entry p)Run(()=>Launch(Full(p)));}
}
