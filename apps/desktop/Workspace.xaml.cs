using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;

namespace PrismLocal;

public partial class Workspace : Window
{
    readonly LocalInference ai = new();
    readonly Dictionary<string,string> buffers = new();
    readonly HashSet<string> dirty = new();
    readonly Dictionary<string,string> originals = new();
    readonly List<ChatTurn> history = new();
    readonly List<int> offsets = new();
    string folder="", active="", conversation="", attachment="", log="", pdf="";
    bool chats, switching, busy;
    CancellationTokenSource? request;
    string Meta => Path.Combine(folder,".prismlocal");
    string Last => Path.Combine(ai.Root,"Data","settings","last-project.txt");
    readonly string? initialProject;
    public Workspace() {
        InitializeComponent();
        Appearance.Apply(this);
        ai.Progress+=s=>Dispatcher.Invoke(()=>Notice(s));
        var manager=ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance;
        if(manager.GetDefinition("Prism LaTeX")==null){
            using var source=typeof(Workspace).Assembly.GetManifestResourceStream("PrismLocal.LaTeX.xshd")!;
            using var xml=System.Xml.XmlReader.Create(source);
            manager.RegisterHighlighting("Prism LaTeX",[".tex",".bib"],ICSharpCode.AvalonEdit.Highlighting.Xshd.HighlightingLoader.Load(xml,manager));
        }
    }
    public Workspace(string project):this(){initialProject=project;}
    async void Start(object sender,RoutedEventArgs e)
    {
        try {
            var sample=Path.Combine(ai.Root,"Projects","Cuaderno de trabajo");
            var previous=initialProject??sample;
            LoadFolder(Directory.Exists(previous)?previous:sample);
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(ai.Root,"Data","cache","viewer"));
            await Viewer.EnsureCoreWebView2Async(env);
            ConfigurePdfPreview();
            DisplayPdf();
        } catch(Exception ex){Notice(ex.Message);}
    }
    void Notice(string s)=>Status.Text=s;
    void Home(object s,RoutedEventArgs e)=>Close();
    void NewChat(object s,RoutedEventArgs e){if(request==null&&!busy)Run(()=>LoadChat(null));}
    void AddAttachment(object s,RoutedEventArgs e)=>PickAttachments();
    void Run(Action action){try{action();}catch(Exception ex){Notice(ex.Message);}}
    void LoadFolder(string path)
    {
        if(busy||request!=null){Notice("Espera a que termine la operación.");return;}
        if(!SaveAll())return;
        var metadata=Path.Combine(path,".prismlocal");
        Directory.CreateDirectory(metadata);
        folder=path; active="";attachment="";log="";failedMain="";RepairButton.Visibility=Visibility.Collapsed;buffers.Clear();originals.Clear();dirty.Clear();
        Project.Content=Path.GetFileName(folder)+"   ⌄"; File.WriteAllText(Last,folder);
        var main=Path.Combine(folder,"main.tex"); if(File.Exists(main))OpenText(main);
        chats=false; Filter.Clear(); Refresh();
        var latest=Directory.GetFiles(Meta,"chat-*.json").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        LoadChat(latest); pdf=Path.ChangeExtension(main,".pdf"); DisplayPdf();Notice(folder);
    }
    void Menu(Button source,params (string title,Action action)[] commands)
    {
        var menu=new ContextMenu();foreach(var command in commands){var item=new MenuItem{Header=command.title};item.Click+=(_,_)=>Run(command.action);menu.Items.Add(item);}menu.PlacementTarget=source;menu.IsOpen=true;
    }
    void ProjectMenu(object s,RoutedEventArgs e)=>Menu(Project,("Abrir carpeta…",()=>{var d=new OpenFolderDialog();if(d.ShowDialog()==true)LoadFolder(d.FolderName);}),("Crear proyecto…",()=>{var d=new SaveFileDialog{Title="Nombre del nuevo proyecto",FileName="Mi proyecto",InitialDirectory=Path.Combine(ai.Root,"Projects")};if(d.ShowDialog()!=true)return;if(Directory.Exists(d.FileName)||File.Exists(d.FileName))throw new IOException("El nombre ya existe.");Directory.CreateDirectory(d.FileName);File.WriteAllText(Path.Combine(d.FileName,"main.tex"),@"\documentclass{article}
\begin{document}
\section{Introducción}
\end{document}");LoadFolder(d.FileName);}));
    IEnumerable<string> ProjectFiles(string dir){
        foreach(var file in Directory.EnumerateFiles(dir))if(!File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))yield return file;
        foreach(var child in Directory.EnumerateDirectories(dir))if(!Path.GetFileName(child).StartsWith('.')&&!File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
            foreach(var file in ProjectFiles(child))yield return file;
    }
    record Row(string Path,string Label){public override string ToString()=>Label;}
    void Refresh(){
        if(folder=="")return;
        var rows=chats?Directory.GetFiles(Meta,"chat-*.json").OrderByDescending(File.GetLastWriteTimeUtc).Select(f=>new Row(f,ChatTitle(f))):
            ProjectFiles(folder).OrderBy(f=>f).Select(f=>new Row(f,Path.GetRelativePath(folder,f)));
        Items.ItemsSource=rows.Where(r=>r.Label.Contains(Filter.Text,StringComparison.CurrentCultureIgnoreCase)).ToList();
    }
    static string ChatTitle(string f){try{return JsonSerializer.Deserialize<List<ChatTurn>>(File.ReadAllText(f))?.FirstOrDefault()?.content.Split('\n')[0]??"Chat";}catch{return Path.GetFileName(f);}}
    void FilesMode(object s,RoutedEventArgs e){chats=false;Run(Refresh);}
    void ChatsMode(object s,RoutedEventArgs e){chats=true;Run(Refresh);}
    void FilterChanged(object s,TextChangedEventArgs e)=>Run(Refresh);
    void Choose(object s,SelectionChangedEventArgs e){if(Items.SelectedItem is Row r)Run(()=>{if(chats){if(request==null)LoadChat(r.Path);}else if(Path.GetExtension(r.Path).Equals(".pdf",StringComparison.OrdinalIgnoreCase)){pdf=r.Path;DisplayPdf();}else OpenText(r.Path);});Items.SelectedIndex=-1;}
    void AddFile(object s,RoutedEventArgs e)=>Menu((Button)s,("Nuevo archivo…",()=>{var d=new SaveFileDialog{InitialDirectory=folder,FileName="notas.tex"};if(d.ShowDialog()!=true)return;CheckDestination(d.FileName);using(File.Open(d.FileName,FileMode.CreateNew)){}Refresh();OpenText(d.FileName);}),("Importar archivos…",()=>{var d=new OpenFileDialog{Multiselect=true};if(d.ShowDialog()!=true)return;foreach(var f in d.FileNames)File.Copy(f,Path.Combine(folder,Path.GetFileName(f)),false);Refresh();}));
    void CheckDestination(string path){if(!Path.GetFullPath(path).StartsWith(folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Elige una ubicación dentro del proyecto.");}
    void OpenText(string path) => OpenTextCore(path, focusEditor: true);
    void OpenTextCore(string path, bool focusEditor){
        if(!buffers.ContainsKey(path)){if(new FileInfo(path).Length>4_000_000)throw new IOException("El editor admite archivos de texto de hasta 4 MB.");var value=File.ReadAllText(path,new UTF8Encoding(false,true));if(value.Contains('\0'))throw new IOException("Este archivo es binario.");buffers[path]=originals[path]=value;}
        switching=true;active=path;Editor.Text=buffers[path];Editor.SyntaxHighlighting=Appearance.Light?null:ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(path));switching=false;OutlineUpdate();ShowEditor(true);if(focusEditor)Editor.Focus();
    }
    void ShowEditor(bool show){Editor.Visibility=Visibility.Visible;Chat.Visibility=Visibility.Visible;DrawTabs();}
    void DrawTabs(){Tabs.Children.Clear();void Tab(string label,bool selected,Action action){var b=new Button{Content=label,Background=selected?Brushes.DimGray:Brushes.Transparent};b.Click+=(_,_)=>Run(action);Tabs.Children.Add(b);}Tab("◌  Chat",Chat.IsVisible,()=>ShowEditor(false));foreach(var path in buffers.Keys)Tab(Path.GetFileName(path)+(dirty.Contains(path)?" •":""),Editor.IsVisible&&path==active,()=>OpenText(path));}
    void Edited(object? s,EventArgs e){if(switching||active=="")return;buffers[active]=Editor.Text;dirty.Add(active);OutlineUpdate();DrawTabs();}
    void OutlineUpdate(){Outline.Items.Clear();offsets.Clear();foreach(Match m in Regex.Matches(Editor.Text,@"(?m)^\s*\\(part|chapter|section|subsection|subsubsection|paragraph|subparagraph)\*?\{([^}]+)\}")){offsets.Add(m.Index);Outline.Items.Add((m.Groups[1].Value.StartsWith("sub")?"    ":"")+m.Groups[2].Value);}}
    void Jump(object s,SelectionChangedEventArgs e){if(Outline.SelectedIndex<0)return;ShowEditor(true);Editor.CaretOffset=offsets[Outline.SelectedIndex];Editor.ScrollToLine(Editor.Document.GetLineByOffset(Editor.CaretOffset).LineNumber);Editor.Focus();}
    static void Atomic(string path,string value){var temp=path+"."+Guid.NewGuid()+".tmp";try{File.WriteAllText(temp,value);File.Move(temp,path,true);}finally{File.Delete(temp);}}
    bool SaveAll(){try{foreach(var f in dirty.ToArray()){if(!File.Exists(f)||File.ReadAllText(f)!=originals[f])throw new IOException("El archivo cambió fuera del editor: "+f);Atomic(f,buffers[f]);originals[f]=buffers[f];dirty.Remove(f);}DrawTabs();return true;}catch(Exception ex){Notice(ex.Message);return false;}}
    void LoadChat(string? path){conversation=path??Path.Combine(Meta,"chat-"+Guid.NewGuid()+".json");history.Clear();Messages.Children.Clear();attachment="";visualAttachments.Clear();Prompt.Clear();if(path!=null)history.AddRange(JsonSerializer.Deserialize<List<ChatTurn>>(File.ReadAllText(path))??[]);foreach(var t in history)Bubble(t);if(history.Count==0)Bubble(new("info","¿En qué trabajamos?"));ShowEditor(false);}
    void Bubble(ChatTurn t){var user=t.role=="user";var text=new TextBox{Text=t.content,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,BorderThickness=new Thickness(0),Background=Brushes.Transparent};var bubble=new Border{Child=text,HorizontalAlignment=user?HorizontalAlignment.Right:HorizontalAlignment.Stretch,Background=Brushes.Transparent,CornerRadius=new CornerRadius(10),Margin=new Thickness(user?32:0,4,0,9),Padding=new Thickness(4)};if(user)bubble.SetResourceReference(Border.BackgroundProperty,"ControlBg");Messages.Children.Add(bubble);Scroll.ScrollToEnd();}
    void Record(ChatTurn t){history.Add(t);Atomic(conversation,JsonSerializer.Serialize(history));Bubble(t);if(chats)Refresh();}
    void Attach(object s,RoutedEventArgs e){if(active=="")return;var snippet=Editor.SelectedText.Length>0?Editor.SelectedText:Editor.Text;attachment=Path.GetFileName(active)+"\n"+snippet[..Math.Min(1200,snippet.Length)];Notice("Adjunto para el próximo mensaje: "+Path.GetFileName(active)+" · "+Math.Min(1200,snippet.Length)+" caracteres");}
    async void Submit(object s,RoutedEventArgs e){
        if(request!=null){request.Cancel();return;}if(busy)return;
        var prompt=Prompt.Text.Trim();if(prompt=="")return;
        Prompt.Clear();await DocumentRequest(prompt,false);
    }
    void PromptKey(object s,KeyEventArgs e){if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;Submit(s,e);}}
    void ToolsMenu(object s,RoutedEventArgs e)=>Menu((Button)s,
        ("Mis proyectos",Close),
        ("Apariencia: Sistema / Claro / Oscuro",()=>Appearance.Choose(this,()=>{Editor.SyntaxHighlighting=Appearance.Light?null:ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance.GetDefinition("Prism LaTeX");})),
        ("Exportar proyecto ZIP…",ExportProject),
        ("Recuento de palabras",WordCount),
        ("Ajustes del modelo…",ModelSettings),
        ("Recuperar copia anterior…",RestoreBackup),
        ("Buscar / reemplazar…",FindReplace),
        ("Renombrar o mover archivo…",()=>ManageFile(false)),
        ("Eliminar archivo…",()=>ManageFile(true)),
        ("Adjuntar archivos, PDF o imagen…",PickAttachments),
        ("Resumir el documento con IA",()=>SubmitDocumentAction("Resume el documento en español. No modifiques el código. Distingue resultados del autor y cuestiones pendientes.")),
        ("Revisar claridad y coherencia",()=>SubmitDocumentAction("Revisa claridad, coherencia y posibles problemas del documento. Enuméralos en español sin modificar aún el código ni inventar datos.")),
        ("Buscar bibliografía local…",FindLiterature),
        ("Proponer cambios en varios archivos…",ProposeEdits),
        ("Guardar todo   Ctrl+S",()=>{if(SaveAll())Notice("Archivos guardados.");}),
        ("Nueva conversación",()=>{if(request==null)LoadChat(null);}),
        ("Adjuntar selección al chat",()=>{Attach(s,e);ShowEditor(false);}),
        ("Revisar respuesta para la selección…",ReviewEdit),
        ("Cerrar pestaña",()=>{if(active==""||!SaveAll())return;buffers.Remove(active);originals.Remove(active);active="";Outline.Items.Clear();if(buffers.Count>0)OpenText(buffers.Keys.Last());else ShowEditor(false);}));
    void ReviewEdit()
    {
        var answer=history.LastOrDefault(t=>t.role=="assistant")?.content;
        if(active=="" || Editor.SelectionLength==0 || answer==null){Notice("Selecciona el texto que quieres reemplazar y genera una respuesta en el chat.");return;}
        var dialog=new Window{Owner=this,Title="Revisar cambio · "+Path.GetRelativePath(folder,active),Width=760,Height=510,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brushes.Black,Foreground=Brushes.White};
        var panel=new DockPanel{Margin=new Thickness(16)};
        var apply=new Button{Content="Aplicar a la selección",HorizontalAlignment=HorizontalAlignment.Right};
        apply.Click+=(_,_)=>dialog.DialogResult=true;DockPanel.SetDock(apply,Dock.Bottom);panel.Children.Add(apply);
        var compare=new Grid(); compare.ColumnDefinitions.Add(new ColumnDefinition());compare.ColumnDefinitions.Add(new ColumnDefinition());
        TextBox Side(string label,string value,int column,bool readOnly){
            var side=new DockPanel{Margin=new Thickness(4)};Grid.SetColumn(side,column);compare.Children.Add(side);
            var title=new TextBlock{Text=label,Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(title,Dock.Top);side.Children.Add(title);
            var field=new TextBox{Text=value,FontFamily=new FontFamily("Consolas"),IsReadOnly=readOnly,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};side.Children.Add(field);return field;
        }
        Side("Selección actual",Editor.SelectedText,0,true);var replacement=Side("Reemplazo propuesto",answer,1,false);
        panel.Children.Add(compare);dialog.Content=panel;if(dialog.ShowDialog()!=true)return;
        var backups=Path.Combine(Meta,"history",Path.GetRelativePath(folder,active));Directory.CreateDirectory(backups);
        File.WriteAllText(Path.Combine(backups,Guid.NewGuid()+".bak"),Editor.Text);
        Editor.SelectedText=replacement.Text;ShowEditor(true);if(SaveAll())Notice("Cambio guardado. Ctrl+Z deshace la edición.");
    }
    void Shortcut(object s,KeyEventArgs e){if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.S){e.Handled=true;if(SaveAll())Notice("Archivos guardados.");}}
    void OpenPdf(object s,RoutedEventArgs e)=>Run(()=>{var d=new OpenFileDialog{InitialDirectory=folder,Filter="Documento PDF|*.pdf"};if(d.ShowDialog()==true){pdf=d.FileName;DisplayPdf();}});
    string failedMain="";
    string MainDocumentPath()
    {
        var main = Path.Combine(folder, "main.tex");
        return File.Exists(main) || !active.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) ? main : active;
    }

    async void Build(object s,RoutedEventArgs e){
        if(busy||request!=null||!SaveAll())return;
        var main=MainDocumentPath();
        if(!File.Exists(main)){Notice("Abre el archivo LaTeX principal.");return;}
        busy=true;try{await CompileDocument(main);}finally{busy=false;}
    }
    async Task<(string? Pdf, string Log)> RunCompiler(string directory, string main, string outputDirectory, CancellationToken token)
    {
        Directory.CreateDirectory(outputDirectory);
        var executable = Path.Combine(ai.Root, "LaTeX", "tectonic", "tectonic.exe");
        if (!File.Exists(executable)) throw new IOException("Falta el compilador Tectonic en la distribución.");
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        start.Environment["TECTONIC_CACHE_DIR"] = Path.Combine(ai.Root, "LaTeX", "cache");
        var localBundle = Path.Combine(ai.Root, "LaTeX", "bundle.zip");
        if (File.Exists(localBundle))
        {
            start.ArgumentList.Add("--bundle");
            start.ArgumentList.Add(new Uri(localBundle).AbsoluteUri);
        }
        foreach (var argument in new[] { "--only-cached", "--untrusted", "--keep-logs", "--synctex", "--outdir", outputDirectory, Path.GetRelativePath(directory, main) })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync();
            token.ThrowIfCancellationRequested();
            throw new IOException("La compilación superó los cinco minutos.");
        }
        var diagnostic = await output + "\n" + await errors;
        var compiled = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(main) + ".pdf");
        return (process.ExitCode == 0 && File.Exists(compiled) ? compiled : null, diagnostic);
    }

    void SetBuildLog(string value)
    {
        log = value;
        File.WriteAllText(Path.Combine(Meta, "build.log"), log);
        RefreshDiagnostics();
    }

    void ShowBuildSuccess(string main)
    {
        pdf = Path.ChangeExtension(main, ".pdf");
        failedMain = "";
        RepairButton.Visibility = Visibility.Collapsed;
        DiagnosticsPanel.Visibility = Visibility.Collapsed;
        DisplayPdf();
        Refresh();
        Notice("PDF actualizado.");
    }

    async Task<bool> CompileDocument(string main)
    {
        BuildButton.IsEnabled = false;
        RepairButton.IsEnabled = false;
        Notice("Compilando " + Path.GetFileName(main) + "…");
        var staging = Path.Combine(Meta, "build-" + Guid.NewGuid());
        try
        {
            var result = await RunCompiler(folder, main, staging, request?.Token ?? CancellationToken.None);
            SetBuildLog(result.Log);
            if (result.Pdf == null) throw new IOException("Falló la compilación. Consulta Registro. Se conserva el último PDF.");
            var destination = Path.ChangeExtension(main, ".pdf");
            File.Move(result.Pdf, destination, true);
            StorePdfSync(result.Pdf, destination, folder);
            ShowBuildSuccess(main);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failedMain = main;
            RepairButton.Visibility = Visibility.Visible;
            DiagnosticsPanel.Visibility = Visibility.Visible;
            Notice(ex.Message);
            return false;
        }
        finally
        {
            BuildButton.IsEnabled = request == null;
            RepairButton.IsEnabled = request == null;
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }
    void ShowLog(object s,RoutedEventArgs e)=>Run(()=>{var path=Path.Combine(Meta,"build.log");if(File.Exists(path)){log=File.ReadAllText(path);RefreshDiagnostics();DiagnosticsPanel.Visibility=DiagnosticsPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;}else Notice("Todavía no hay registro de compilación.");});
    void ClosingWindow(object? s,CancelEventArgs e){if(busy){e.Cancel=true;Notice("Compilación en curso.");return;}if(!SaveAll()){e.Cancel=MessageBox.Show("Hay cambios que no se han podido guardar. ¿Cerrar y descartarlos?","Prism Local",MessageBoxButton.YesNo)!=MessageBoxResult.Yes;if(e.Cancel)return;}request?.Cancel();ai.Dispose();Viewer.Dispose();}
}
